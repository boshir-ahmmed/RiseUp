using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Common;
using RiseUp.Entities.Governance;
using RiseUp.Entities.Identity;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Media;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Startups;

namespace RiseUp.DataAccess.Seed;

public sealed partial class DemoDataSeeder
{
    private const string NetworkVersion = "seed:network:v1";
    // Independent demo databases can share the same private-media directory in Visual Studio.
    private string networkEdition = "";
    private const int FounderCount = 200;
    private const int InvestorCount = 120;

    private sealed record Venture(string Product, string Sector, string Work, string Unit, string Logo, string Field);
    private static readonly Venture[] Ventures =
    [
        new("Dispatch", "Logistics", "coordinate return loads for independent carriers", "carriers", "farhan", "freight"),
        new("Ledger", "Fintech", "reconcile daily sales for neighbourhood retailers", "shops", "nabila", "grocery"),
        new("Care", "Healthtech", "manage follow-up visits for rural clinics", "clinics", "mahin", "clinic"),
        new("Classroom", "Edtech", "deliver offline lessons to secondary schools", "schools", "sabbir", "school"),
        new("Grid", "Climate & Energy", "monitor solar installations for village cooperatives", "sites", "ishrat", "solar"),
        new("Market", "E-commerce", "connect wholesale suppliers with local retailers", "suppliers", "rezaul", "market"),
        new("Fibre", "Manufacturing", "produce moulded fibre packaging for exporters", "buyers", "tasnim", "jute"),
        new("Harvest", "Agritech", "plan harvest collections for producer groups", "farms", "ayesha", "farm"),
        new("Forecast", "AI", "forecast seasonal stock levels for shopkeepers", "retailers", "nabila", "grocery"),
        new("Basket", "Consumer", "schedule recurring neighbourhood grocery deliveries", "households", "rezaul", "market"),
        new("Workshop", "Robotics", "maintain packaging equipment for local factories", "workshops", "tasnim", "jute"),
        new("Shield", "Cybersecurity", "help schools manage account recovery and secure backups", "schools", "sabbir", "school"),
        new("Sensor", "Deeptech / Hardware", "monitor uptime on shared solar equipment", "installers", "ishrat", "solar"),
        new("Portal", "SaaS", "coordinate appointments across community clinics", "practices", "mahin", "clinic"),
        new("Pantry", "CPG / D2C", "package shelf-stable snacks for neighbourhood stores", "stockists", "tasnim", "jute"),
        new("Culture", "Biotech", "track batches at dairy fermentation cooperatives", "dairies", "ayesha", "farm"),
        new("Studio", "Gaming / VR", "build interactive learning games for classrooms", "classrooms", "sabbir", "school"),
        new("Build", "Devtools", "track release quality for merchant software teams", "developers", "nabila", "grocery"),
        new("Record", "Web3 / Crypto", "verify shipment receipts across freight cooperatives", "dispatchers", "farhan", "freight"),
        new("Supply", "Defense", "track procurement paperwork for institutional suppliers", "suppliers", "rezaul", "market"),
        new("Exchange", "Generalist", "coordinate shared services for local enterprises", "businesses", "farhan", "freight")
    ];
    private static readonly string[] Brands = ["Aruna", "Bhor", "Charu", "Dheu", "Ekota", "Falguni", "Gagan", "Hridoy", "Icche", "Jonaki",
        "Kheya", "Lalima", "Mitali", "Nabik", "Orchid", "Purbasha", "Rodela", "Shaluk", "Tori", "Ujaan", "Bakul", "Kadam", "Polash", "Shimul", "Shiuli"];
    private static readonly string[] Cities = ["Dhaka", "Khulna", "Sylhet", "Chattogram", "Rajshahi", "Barishal", "Rangpur", "Bogura", "Cumilla"];
    private static readonly string[] Given = ["Adiba", "Arman", "Bushra", "Dev", "Esha", "Fahim", "Humaira", "Irfan", "Jannat", "Kaisar",
        "Labiba", "Mahdi", "Nusaira", "Omar", "Puja", "Raihan", "Samia", "Tuhin", "Urmi", "Zayan"];
    private static readonly string[] Family = ["Rahman", "Kabir", "Chowdhury", "Alam", "Karim", "Haque", "Sen", "Hasan", "Jahan", "Sarker",
        "Mahmud", "Biswas", "Hossain", "Khan", "Islam", "Ahmed", "Noor", "Talukder"];

    private static string PersonName(int index) => $"{Given[index % Given.Length]} {Family[index / Given.Length]}";
    private static string DemoEmail(string role, int index) => $"{role}{index + 1:D3}@network.riseup.example";

    private async Task SeedNetworkAsync(CancellationToken ct)
    {
        // This audit entry commits in the same serializable transaction as the entire edition.
        // Edits, deletions, wallet balances and relative dates survive every subsequent startup.
        var installed = await db.AdminAudit.AsNoTracking().Where(a => a.CorrelationId == NetworkVersion)
            .Select(a => a.Target).SingleOrDefaultAsync(ct);
        networkEdition = installed ?? Guid.NewGuid().ToString("N");
        if (installed is not null)
        {
            await RestoreNetworkArtAsync(ct);
            return;
        }

        var now = clock.UtcNow;
        var hash = hasher.Hash(DemoPassword);
        UserAccount Account(int n, int person, PrimaryRole role)
        {
            var email = DemoEmail(role == PrimaryRole.Founder ? "founder" : "investor", n);
            return new() { Email = email, NormalizedEmail = email.ToUpperInvariant(), FullName = PersonName(person),
                PrimaryRole = role, EmailVerified = true, PasswordHash = hash, AcceptedTermsVersion = "0.1", AcceptedPrivacyVersion = "0.1",
                PolicyAcceptedAtUtc = now.AddDays(-120), CreatedAtUtc = now.AddDays(-120) };
        }

        var founders = Enumerable.Range(0, FounderCount).Select(n => Account(n, n, PrimaryRole.Founder)).ToArray();
        var backers = Enumerable.Range(0, InvestorCount).Select(n => Account(n, FounderCount + n, PrimaryRole.Investor)).ToArray();
        db.UserAccounts.AddRange(founders);
        db.UserAccounts.AddRange(backers);
        await db.SaveChangesAsync(ct);

        var companies = founders.Select((founder, n) =>
        {
            var v = Ventures[n % Ventures.Length];
            var name = $"{Brands[n / Ventures.Length]} {v.Product}";
            var city = Cities[n % Cities.Length];
            return new Startup { PublicationStatus = PublicationStatus.Published, ProductStage = ProductStage.Mvp, Country = "Bangladesh", City = city, OwnerAccountId = founder.Id, Name = name, NormalizedLegalName = name.ToUpperInvariant(), Location = city,
                Tagline = $"Tools to {v.Work}.", Description = $"{name} works with {v.Unit} in {city} to {v.Work}. Our pilot team tracks repeat use every month.",
                FoundingYear = now.Year - 2 - n % 5, Industry = v.Sector, Stage = (FundingStage)(1 + n / Ventures.Length % 4),
                FundingGoalBdt = 2_000_000m + 250_000m * (n % 60), Website = $"https://venture{n + 1:D3}.riseup.example", Tags = v.Sector,
                VerificationStatus = VerificationStatus.Verified, VerifiedUntilUtc = now.AddDays(300), WelcomeTokensGranted = true,
                ColorIndex = n, CreatedAtUtc = now.AddDays(-119), Metrics = [new() { Name = $"Active {v.Unit}", Value = (17 + n * 3).ToString() }] };
        }).ToArray();
        db.Startups.AddRange(companies);
        var investors = backers.Select((u, n) =>
        {
            var v = Ventures[n % Ventures.Length];
            var investor = new InvestorProfile { AffiliationVerified = true, NoFeePledgeAcceptedAtUtc = now, AccountId = u.Id, DisplayName = u.FullName, Affiliation = $"{Brands[n % Brands.Length]} Capital",
                InvestorType = n % 3 == 0 ? "Angel" : "Venture fund", PreferredIndustries = $"{v.Sector},{Ventures[(n + 3) % Ventures.Length].Sector}",
                PreferredStages = n % 3 == 0 ? "PreSeed,Seed" : "Seed,SeriesA", TicketMinBdt = 250_000m * (1 + n % 6),
                TicketMaxBdt = 6_000_000m + n % 20 * 500_000m, Location = Cities[n % Cities.Length], ColorIndex = n + 2,
                Bio = $"I invest in {v.Sector.ToLowerInvariant()} businesses that can demonstrate repeat use among local {v.Unit}.",
                ReceivePitches = true, VerificationStatus = VerificationStatus.Verified, VerifiedUntilUtc = now.AddDays(300), CreatedAtUtc = now.AddDays(-119) };
            for (var deal = 0; deal < 3; deal++)
            {
                var company = companies[(n + deal * Ventures.Length) % companies.Length];
                investor.Claims.Add(new() { StartupName = company.Name, Round = deal == 0 ? "Pre-seed" : "Seed",
                    Year = now.Year - (deal % 2 + 1), IsConfirmed = deal != 2 });
            }
            return investor;
        }).ToArray();
        db.InvestorProfiles.AddRange(investors);
        await db.SaveChangesAsync(ct);
        db.ChangeTracker.Clear();

        for (var n = 0; n < investors.Length; n++)
        {
            var investor = investors[n];
            var photo = await NetworkArtAsync($"portrait-{Portraits[n % Portraits.Length].Portrait}.jpg", MediaKind.ProfilePhoto, null, backers[n].Id, null, ct);
            var venture = Ventures[n % Ventures.Length];
            var logo = await NetworkArtAsync($"logo-{venture.Logo}.jpg", MediaKind.ProfileLogo, null, backers[n].Id, null, ct);
            var cover = await NetworkArtAsync($"field-{venture.Field}.jpg", MediaKind.ProfileCover, null, backers[n].Id, null, ct);
            await db.SaveChangesAsync(ct);
            db.MemberProfiles.Add(new() { AccountId = backers[n].Id, LogoMediaId = logo.Id, CoverMediaId = cover.Id, Headline = $"{investor.InvestorType} · {investor.Affiliation}",
                Location = investor.Location, Bio = investor.Bio, PhotoMediaId = photo.Id });
            await db.SaveChangesAsync(ct);
            db.ChangeTracker.Clear();
        }

        var package = await db.TokenPackages.AsNoTracking().Where(p => p.Tokens == 25).OrderBy(p => p.Id).FirstAsync(ct);
        var featuredInvestor = await db.ConnectionRequests.Where(r => r.IdempotencyKey == "seed:r0").Select(r => r.InvestorId).SingleAsync(ct);
        for (var n = 0; n < companies.Length; n++)
        {
            await SeedVentureAsync(n, companies[n], founders[n], investors, featuredInvestor, package, hash, now, ct);
            db.ChangeTracker.Clear();
        }
        db.AdminAudit.Add(new AdminActionAudit { ActorRole = "Development seeder", Action = "Installed fictional investor and startup network",
            Target = networkEdition, Reason = "200 founders, 120 investors and their related activity.", CorrelationId = NetworkVersion });
        await db.SaveChangesAsync(ct);
    }
}
