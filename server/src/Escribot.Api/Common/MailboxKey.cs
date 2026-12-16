namespace Escribot.Api.Common;

/// <summary>
/// The mailbox an email address delivers to, as far as can be told from the address:
/// lower case, without a <c>+tag</c>, and for Gmail without dots, since
/// <c>a.b+x@gmail.com</c> and <c>ab@gmail.com</c> reach the same inbox. One mailbox gets
/// one Free allowance, however many accounts it verifies.
/// </summary>
public static class MailboxKey
{
    private static readonly HashSet<string> GmailDomains = new(StringComparer.Ordinal) { "gmail.com", "googlemail.com" };

    public static string For(string email)
    {
        var address = email.Trim().ToLowerInvariant();
        var at = address.LastIndexOf('@');
        if (at <= 0 || at == address.Length - 1)
        {
            return address;
        }

        var local = address[..at];
        var domain = address[(at + 1)..];

        var plus = local.IndexOf('+');
        if (plus > 0)
        {
            local = local[..plus];
        }

        if (GmailDomains.Contains(domain))
        {
            local = local.Replace(".", string.Empty, StringComparison.Ordinal);
            domain = "gmail.com";
        }

        return $"{local}@{domain}";
    }
}
