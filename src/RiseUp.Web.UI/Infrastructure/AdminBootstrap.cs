using System.Security.Cryptography;
using System.Text;
using RiseUp.DataAccess.Services;
using RiseUp.Framework.Constants;

namespace RiseUp.Web.UI.Infrastructure;

public static class AdminBootstrap
{
    public static async Task<int> RunAsync(IServiceProvider services)
    {
        if (Console.IsInputRedirected)
        {
            Console.Error.WriteLine("Run --bootstrap-admin from a private interactive terminal. Redirected input is refused.");
            return 1;
        }
        Console.WriteLine("First administrator setup. The database must already be migrated. Keep this terminal private.");
        Console.Write("Full name: ");
        var name = Console.ReadLine() ?? "";
        Console.Write("Email (operator must verify ownership): ");
        var email = Console.ReadLine() ?? "";
        Console.WriteLine(PasswordPolicy.Requirements);
        var password = ReadSecret("Password: ");
        if (password != ReadSecret("Confirm password: "))
        {
            Console.Error.WriteLine("Passwords do not match. No administrator was created.");
            return 1;
        }
        var key = RandomNumberGenerator.GetBytes(20);
        var base32 = Base32(key);
        Console.WriteLine("Add a time-based entry to your authenticator (SHA-1, six digits, 30 seconds).");
        Console.WriteLine($"Issuer: RiseUp | Account: {email} | Setup key: {base32}");
        Console.WriteLine("Store the setup key in your approved secret vault for recovery; it is not logged by RiseUp.");
        var code = ReadSecret("Current authenticator code: ");
        using var scope = services.CreateScope();
        var result = await scope.ServiceProvider.GetRequiredService<AdminBootstrapper>()
            .CreateAsync(name, email, password, Convert.ToBase64String(key), code);
        Console.WriteLine(result.IsSuccess ? "Administrator created. Start the website normally and sign in with your authenticator." : result.Error.Message);
        return result.IsSuccess ? 0 : 1;
    }

    private static string ReadSecret(string prompt)
    {
        Console.Write(prompt);
        var value = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter) { Console.WriteLine(); return value.ToString(); }
            if (key.Key == ConsoleKey.Backspace) { if (value.Length > 0) value.Length--; }
            else if (!char.IsControl(key.KeyChar)) value.Append(key.KeyChar);
        }
    }

    private static string Base32(byte[] bytes)
    {
        const string alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
        var result = new StringBuilder();
        var buffer = 0;
        var bits = 0;
        foreach (var value in bytes)
        {
            buffer = (buffer << 8) | value;
            bits += 8;
            while (bits >= 5) { bits -= 5; result.Append(alphabet[(buffer >> bits) & 31]); }
        }
        if (bits > 0) result.Append(alphabet[(buffer << (5 - bits)) & 31]);
        return result.ToString();
    }
}
