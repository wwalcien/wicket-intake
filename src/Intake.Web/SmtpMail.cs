using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace Intake.Web;

public sealed class SmtpMail
{
    private readonly IConfiguration _config;
    private readonly ILogger<SmtpMail> _log;

    public SmtpMail(IConfiguration config, ILogger<SmtpMail> log)
    {
        _config = config;
        _log = log;
    }

    public async Task SendAsync(string to, string subject, string text, string? replyTo, CancellationToken ct = default)
    {
        var host = _config["Mail:Host"];
        var user = _config["Mail:User"];
        var password = _config["Mail:Password"];
        var fromAddress = _config["Mail:FromAddress"];
        var fromName = _config["Mail:FromName"];
        var port = _config.GetValue("Mail:Port", 465);
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(fromAddress))
            throw new InvalidOperationException("Mail is not configured. Set Mail:Host, Mail:User, Mail:FromAddress, and Mail:Password.");

        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(string.IsNullOrWhiteSpace(fromName) ? fromAddress : fromName, fromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        if (!string.IsNullOrWhiteSpace(replyTo) && replyTo.Contains('@'))
            message.ReplyTo.Add(MailboxAddress.Parse(replyTo));
        message.Subject = subject;
        message.Body = new TextPart("plain") { Text = text };

        using var client = new SmtpClient { Timeout = 20_000, CheckCertificateRevocation = false };
        var secure = port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
        await client.ConnectAsync(host, port, secure, ct);
        await client.AuthenticateAsync(user, password, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        _log.LogInformation("Mailed {Subject} to {To}", subject, to);
    }
}

public sealed class FirmMail
{
    private readonly SmtpMail _smtp;

    public FirmMail(SmtpMail smtp) => _smtp = smtp;

    public Task SendInviteAsync(string to, string firm, string link, DateTimeOffset expires, string? replyTo, CancellationToken ct = default)
    {
        var text = firm + " invited you to complete your forms.\n\n"
            + "Open this link and choose a password. We then email a six-digit code to confirm the address. There is no authenticator app.\n\n"
            + link + "\n\nThe link expires on " + expires.ToString("dd MMM yyyy") + ".";
        return _smtp.SendAsync(to, firm + " invited you to complete your forms", text, replyTo, ct);
    }

    public Task SendReturningInviteAsync(string to, string firm, string link, DateTimeOffset expires, string? replyTo, CancellationToken ct = default)
    {
        var text = "Your representative at " + firm + " has sent you a form to fill out.\n\n"
            + "Log in to your account. We email a six-digit code to confirm it is you. There is no authenticator app.\n\n"
            + link + "\n\nThe form is available until " + expires.ToString("dd MMM yyyy") + ".";
        return _smtp.SendAsync(to, firm + " sent you a form to fill out", text, replyTo, ct);
    }

    public Task SendCodeAsync(string to, string firm, string code, string? replyTo, CancellationToken ct = default)
    {
        var text = "Your confirmation code for " + firm + " is " + code + ".\n\nIt expires in 15 minutes. If you did not ask for this, you can ignore this email.";
        return _smtp.SendAsync(to, "Your " + firm + " confirmation code", text, replyTo, ct);
    }

    public Task SendSignInCodeAsync(string to, string firm, string code, string? replyTo, CancellationToken ct = default)
    {
        var text = "Your sign-in code for " + firm + " is " + code + ".\n\nIt expires in 15 minutes. If you did not try to sign in, you can ignore this email.";
        return _smtp.SendAsync(to, "Your " + firm + " sign-in code", text, replyTo, ct);
    }
}
