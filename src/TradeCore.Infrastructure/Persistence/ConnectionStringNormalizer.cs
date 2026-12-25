using Npgsql;

namespace TradeCore.Infrastructure.Persistence;

public static class ConnectionStringNormalizer
{
    public static string Normalize(string? configuredConnectionString, string? databaseUrl)
    {
        var candidate = ChooseCandidate(configuredConnectionString, databaseUrl);
        if (string.IsNullOrWhiteSpace(candidate))
        {
            throw new InvalidOperationException(
                "No database connection string is configured. Set ConnectionStrings:DefaultConnection or DATABASE_URL.");
        }

        var trimmed = candidate.Trim();
        if (trimmed.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
        {
            return ConvertPostgresUriToNpgsql(trimmed);
        }

        return trimmed;
    }

    private static string? ChooseCandidate(string? configuredConnectionString, string? databaseUrl)
    {
        if (!string.IsNullOrWhiteSpace(databaseUrl))
        {
            if (string.IsNullOrWhiteSpace(configuredConnectionString) ||
                configuredConnectionString.Contains("Host=localhost", StringComparison.OrdinalIgnoreCase) ||
                configuredConnectionString.Contains("Host=127.0.0.1", StringComparison.OrdinalIgnoreCase))
            {
                return databaseUrl;
            }
        }

        return configuredConnectionString;
    }

    private static string ConvertPostgresUriToNpgsql(string rawUri)
    {
        var uri = new Uri(rawUri);
        var userInfoParts = uri.UserInfo.Split(':', 2);
        var username = userInfoParts.Length > 0 ? Uri.UnescapeDataString(userInfoParts[0]) : string.Empty;
        var password = userInfoParts.Length > 1 ? Uri.UnescapeDataString(userInfoParts[1]) : string.Empty;
        var database = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.Port > 0 ? uri.Port : 5432,
            Database = database,
            Username = username,
            Password = password
        };

        if (!string.IsNullOrEmpty(uri.Query))
        {
            var query = uri.Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                var key = Uri.UnescapeDataString(kv[0]).Trim().ToLowerInvariant();
                var value = kv.Length > 1 ? Uri.UnescapeDataString(kv[1]).Trim() : string.Empty;

                switch (key)
                {
                    case "sslmode":
                        if (Enum.TryParse<SslMode>(value, ignoreCase: true, out var sslMode))
                        {
                            builder.SslMode = sslMode;
                        }
                        break;
                    case "channel_binding":
                        // Managed providers like Neon append channel_binding=require; Npgsql handles TLS automatically.
                        break;
                    case "pooling":
                        if (bool.TryParse(value, out var pooling))
                        {
                            builder.Pooling = pooling;
                        }
                        break;
                }
            }
        }

        return builder.ConnectionString;
    }
}
