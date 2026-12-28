using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using RiseUp.DataAccess;
using RiseUp.DataAccess.Seed;
using RiseUp.Entities.Abstractions;

namespace RiseUp.Web.SmokeTests;

public sealed class HostedCheckoutTests
{
    private sealed class TestStore : IHostedPaymentGateway
    {
        public PaymentMode Mode => PaymentMode.HostedTest;
        public string Name => "Test store";
        public string Order { get; private set; } = "";
        public int Sessions { get; private set; }
        public int Lookups { get; private set; }
        public bool Settled { get; set; }

        public Task<CheckoutSession> CreateCheckoutAsync(string orderNumber, decimal amountBdt, CheckoutCustomer customer, CancellationToken ct)
        {
            Assert.StartsWith("RT-", orderNumber);
            Assert.Equal(500m, amountBdt);
            Assert.Equal("buyer@example.com", customer.Email);
            Assert.Equal("http://127.0.0.1:5214/", customer.LocalReturnOrigin?.AbsoluteUri);
            Sessions++;
            Order = orderNumber;
            return Task.FromResult(new CheckoutSession("https://sandbox.sslcommerz.com/pay", Name, true));
        }

        public Task<ProviderPayment> CheckAsync(string orderNumber, string? validationId, CancellationToken ct)
        {
            Lookups++;
            return Task.FromResult(new ProviderPayment(Settled ? ProviderOutcome.Paid : ProviderOutcome.Pending,
                Order, 500, "BDT", "demo-bank-ref", "VISA"));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HostedReturnAndOwnerLookupOnlyCreditAfterIndependentConfirmation(bool paidAtReturn)
    {
        var store = new TestStore();
        await using var factory = new RiseUpFactory();
        await using var app = factory.WithWebHostBuilder(b =>
            b.ConfigureTestServices(s => s.AddSingleton<IPaymentGateway>(store)));
        HttpClient Browser() => app.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false, BaseAddress = new Uri("http://127.0.0.1:5214")
        });
        async Task<int> Balance()
        {
            using var scope = app.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<RiseUpDbContext>().Wallets
                .Where(w => w.StartupId == 1).Select(w => w.PurchasedBalance).SingleAsync();
        }
        async Task<HttpClient> SignIn(string email)
        {
            var browser = Browser();
            var response = await browser.PostAsync("/login", Form(await browser.GetStringAsync("/login"),
                new() { ["Identifier"] = email, ["Password"] = DemoDataSeeder.DemoPassword }));
            Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
            return browser;
        }
        using var founder = await SignIn("farhan@nodifreight.example");
        var before = await Balance();
        using var wallet = await founder.GetAsync("/wallet");
        var html = await wallet.Content.ReadAsStringAsync();
        Assert.Contains("Review purchase", html);
        Assert.Contains("/wallet/checkout", html);
        Assert.DoesNotContain("sandbox.sslcommerz.com", wallet.Headers.GetValues("Content-Security-Policy").Single());
        using var review = await founder.GetAsync("/wallet/checkout?packageId=1");
        var page = await review.Content.ReadAsStringAsync();
        Assert.Contains("Open sandbox checkout", page);
        Assert.Contains("10 RiseUp credits", page);
        Assert.Contains("/brand/payments/bkash.svg", page);
        Assert.DoesNotContain("billing.Address", page);
        Assert.True(review.Headers.CacheControl?.NoStore);
        Assert.Contains("form-action 'self' https://sandbox.sslcommerz.com;", review.Headers.GetValues("Content-Security-Policy").Single());
        var ticket = Regex.Match(page, "name=\"review\" value=\"([^\"]+)\"").Groups[1].Value;
        Assert.NotEmpty(ticket);
        FormUrlEncodedContent Buy(string id, string token) => Form(page, new() { ["packageId"] = id, ["review"] = token });
        Assert.Equal(HttpStatusCode.BadRequest, (await founder.PostAsync("/wallet/buy", Buy("2", ticket))).StatusCode);
        Assert.Equal("/wallet", (await founder.PostAsync("/wallet/buy", Buy("1", "invalid"))).Headers.Location?.OriginalString);
        Assert.Equal(0, store.Sessions);
        using var start = await founder.PostAsync("/wallet/buy", Buy("1", ticket));
        Assert.Equal("sandbox.sslcommerz.com", start.Headers.Location?.Host);
        var repeated = await founder.PostAsync("/wallet/buy", Buy("1", ticket));
        Assert.Contains(store.Order, repeated.Headers.Location!.OriginalString);
        Assert.Equal(1, store.Sessions);
        var waiting = await founder.GetStringAsync(repeated.Headers.Location);
        Assert.Contains("Check payment", waiting);
        Assert.DoesNotContain("Print or save PDF", waiting);
        Assert.Equal(HttpStatusCode.NotFound, (await founder.GetAsync("/wallet/sandbox-checkout/" + store.Order)).StatusCode);

        using var callback = Browser();
        var posted = new Dictionary<string, string> { ["tran_id"] = store.Order, ["val_id"] = "test", ["status"] = "VALID", ["amount"] = "99999" };
        await callback.GetAsync("/payments/return?tran_id=" + store.Order);
        Assert.Equal(0, store.Lookups);
        store.Settled = paidAtReturn;
        var returned = await callback.PostAsync("/payments/return", new FormUrlEncodedContent(posted));
        Assert.Equal(HttpStatusCode.Redirect, returned.StatusCode);
        Assert.Contains(store.Order, returned.Headers.Location!.ToString());
        Assert.Equal(before + (paidAtReturn ? 10 : 0), await Balance());
        if (!paidAtReturn)
        {
            using var other = await SignIn("hello@takaledger.example");
            Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(returned.Headers.Location)).StatusCode);
            var wrongWallet = await other.PostAsync("/wallet/buy", Form(await other.GetStringAsync("/wallet"),
                new() { ["packageId"] = "1", ["review"] = ticket }));
            Assert.Equal("/wallet", wrongWallet.Headers.Location?.OriginalString);
            Assert.Equal(1, store.Sessions);
            var fields = new Dictionary<string, string> { ["orderNumber"] = store.Order };
            Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsync("/wallet/check-payment",
                Form(await other.GetStringAsync("/wallet"), fields))).StatusCode);
            Assert.Equal(1, store.Lookups);
            store.Settled = true;
            await founder.PostAsync("/wallet/check-payment", Form(await founder.GetStringAsync("/wallet"), fields));
            Assert.Equal(before + 10, await Balance());
        }
        await callback.PostAsync("/payments/sslcommerz/ipn", new FormUrlEncodedContent(posted));
        Assert.Equal(before + 10, await Balance());
        var receipt = await founder.GetStringAsync(returned.Headers.Location);
        Assert.Contains("Credits added to your wallet", receipt);
        Assert.Contains("Print or save PDF", receipt);
        Assert.Contains("demo-bank-ref", receipt);
        Assert.Contains("No real charge", receipt);
        Assert.Contains("View receipt", await founder.GetStringAsync("/wallet"));
    }

    private static FormUrlEncodedContent Form(string html, Dictionary<string, string> fields)
    {
        fields["__RequestVerificationToken"] = Regex.Match(html, "name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"").Groups[1].Value;
        return new(fields);
    }
}
