// Connects to a database with the az sign-in. The installed sqlcmd can only do that through a sign-in window.
//   dotnet run -- <server> <database>                    prints whether the connection works and may create users
//   dotnet run -- <server> <database> <identity name>    runs infra/sql-user.sql for that managed identity
// A serverless database that is paused, or not ready yet, gets three minutes. Prints no ids, addresses or tokens.
using System.Text.RegularExpressions;
using Azure.Core;
using Azure.Identity;
using Microsoft.Data.SqlClient;

if (args.Length is < 2 or > 3)
{
    Console.WriteLine("Usage: dotnet run -- <server> <database> [identity name]");
    return 2;
}

var token = await new AzureCliCredential().GetTokenAsync(new TokenRequestContext(["https://database.windows.net/.default"]));
var end = DateTime.UtcNow.AddMinutes(3);
while (true)
{
    try
    {
        await using var connection = new SqlConnection($"Server=tcp:{args[0]}.database.windows.net,1433;Database={args[1]};Encrypt=True;Connect Timeout=30");
        connection.AccessToken = token.Token;
        await connection.OpenAsync();

        if (args.Length == 3)
        {
            if (!Regex.IsMatch(args[2], "^id-[a-z0-9]{3,17}$")) throw new ArgumentException("The identity name must look like id-<app>.");
            var folder = new DirectoryInfo(Environment.CurrentDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "infra", "sql-user.sql"))) folder = folder.Parent;
            var script = await File.ReadAllTextAsync(Path.Combine(folder?.FullName ?? ".", "infra", "sql-user.sql"));
            await using var create = new SqlCommand(script.Replace("<identity-name>", args[2]), connection);
            await create.ExecuteNonQueryAsync();
        }

        await using var query = new SqlCommand("""
            SELECT CONCAT('connected; may create users: ', IIF(HAS_PERMS_BY_NAME(NULL, 'DATABASE', 'ALTER ANY USER') = 1, 'yes', 'no'),
              '; roles of the identity: ', (SELECT STRING_AGG(r.name, ', ') WITHIN GROUP (ORDER BY r.name)
                FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id = m.role_principal_id
                JOIN sys.database_principals u ON u.principal_id = m.member_principal_id WHERE u.name = @name))
            """, connection);
        query.Parameters.AddWithValue("@name", args.Length == 3 ? args[2] : "");
        Console.WriteLine(await query.ExecuteScalarAsync());
        return 0;
    }
    catch (SqlException ex) when (ex.Number is 40613 or 40197 or 40501 or 49918 or -2 && DateTime.UtcNow < end)
    {
        Console.WriteLine($"database not ready (error {ex.Number}); trying again");
        await Task.Delay(TimeSpan.FromSeconds(15));
    }
    catch (SqlException ex)
    {
        var text = Regex.Replace(ex.Message, @"\d+\.\d+\.\d+\.\d+", "<address>");
        Console.WriteLine($"FAILED (error {ex.Number}): {Regex.Replace(text, @"[0-9a-fA-F-]{36}|\S+@\S+", "<id>")}");
        return 1;
    }
}
