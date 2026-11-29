namespace EEWTelop.Application.Configuration;

public static class ProviderDisplayNames
{
    public const string Dmdata = "Project DM-D.S.S";

    public static string FromId(string providerId) =>
        string.Equals(providerId, "dmdata.jp", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(providerId, "dmdata", StringComparison.OrdinalIgnoreCase)
            ? Dmdata
            : providerId;
}
