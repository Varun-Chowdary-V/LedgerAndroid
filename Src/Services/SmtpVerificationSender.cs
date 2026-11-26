using System.Net.Sockets;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Utility;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;

namespace LedgerAndroid.Src.Services;

/// <summary>
/// Shared SMTP delivery helper and configuration store for password recovery emails.
/// </summary>
public static class SmtpVerificationSender
{
    private const string HostPrefKey = "smtp_host";
    private const string PortPrefKey = "smtp_port";
    private const string UserSecureKey = "smtp_sender_email";
    private const string PasswordSecureKey = "smtp_sender_password";

    public const string DefaultHost = "smtp.office365.com";
    public const int DefaultPort = 587;

    public static async Task<(string Host, int Port, string SenderEmail, bool HasSavedPassword)> LoadConfigAsync()
    {
        var host = Preferences.Default.Get(HostPrefKey, string.Empty);
        var port = Preferences.Default.Get(PortPrefKey, DefaultPort);
        if (port <= 0)
            port = DefaultPort;

        string senderEmail = string.Empty;
        string senderPassword = string.Empty;
        try
        {
            senderEmail = await SecureStorage.Default.GetAsync(UserSecureKey) ?? string.Empty;
            senderPassword = await SecureStorage.Default.GetAsync(PasswordSecureKey) ?? string.Empty;
        }
        catch
        {
            senderEmail = Preferences.Default.Get(UserSecureKey, string.Empty);
            senderPassword = Preferences.Default.Get(PasswordSecureKey, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(senderEmail))
            senderEmail = Preferences.Default.Get(UserSecureKey, string.Empty);
        if (string.IsNullOrWhiteSpace(senderPassword))
            senderPassword = Preferences.Default.Get(PasswordSecureKey, string.Empty);

        if (string.IsNullOrWhiteSpace(senderEmail))
            senderEmail = BuildConfig.ImapUsername;

        if (string.IsNullOrWhiteSpace(senderPassword))
            senderPassword = BuildConfig.ImapPassword;

        if (string.IsNullOrWhiteSpace(host))
            host = InferHostFromEmail(senderEmail);

        return (host, port, senderEmail, !string.IsNullOrEmpty(senderPassword));
    }

    public static async Task SaveConfigAsync(string host, int port, string senderEmail, string? newAppPassword)
    {
        var cleanHost = string.IsNullOrWhiteSpace(host) ? InferHostFromEmail(senderEmail) : host.Trim();
        var cleanPort = port > 0 && port <= 65535 ? port : DefaultPort;
        var cleanEmail = senderEmail?.Trim() ?? string.Empty;

        Preferences.Default.Set(HostPrefKey, cleanHost);
        Preferences.Default.Set(PortPrefKey, cleanPort);

        try
        {
            if (string.IsNullOrWhiteSpace(cleanEmail))
            {
                SecureStorage.Default.Remove(UserSecureKey);
                Preferences.Default.Remove(UserSecureKey);
            }
            else
            {
                await SecureStorage.Default.SetAsync(UserSecureKey, cleanEmail);
            }

            if (!string.IsNullOrWhiteSpace(newAppPassword))
                await SecureStorage.Default.SetAsync(PasswordSecureKey, newAppPassword);
        }
        catch (Exception ex)
        {
            Logger.Warning($"SecureStorage fallback for SMTP email: {ex.Message}");
            if (!string.IsNullOrWhiteSpace(cleanEmail))
                Preferences.Default.Set(UserSecureKey, cleanEmail);
            if (!string.IsNullOrWhiteSpace(newAppPassword))
                Preferences.Default.Set(PasswordSecureKey, newAppPassword);
        }
    }

    public static async Task<OperationResult> SendVerificationCodeAsync(
        string toEmail,
        string recipientName,
        string code,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(toEmail) || !toEmail.Contains('@') || !toEmail.Contains('.'))
            return OperationResult.Fail("This account does not have a valid email address.");

        if (Connectivity.Current.NetworkAccess != NetworkAccess.Internet)
            return OperationResult.Fail("No internet connection. Please connect to the internet and try again.");

        var (host, port, senderEmail, _) = await LoadConfigAsync();
        string senderPassword = string.Empty;
        try
        {
            senderPassword = await SecureStorage.Default.GetAsync(PasswordSecureKey) ?? string.Empty;
        }
        catch
        {
            senderPassword = Preferences.Default.Get(PasswordSecureKey, string.Empty);
        }

        if (string.IsNullOrWhiteSpace(senderPassword))
            senderPassword = Preferences.Default.Get(PasswordSecureKey, string.Empty);

        if (string.IsNullOrWhiteSpace(senderPassword))
            senderPassword = BuildConfig.ImapPassword;

        if (string.IsNullOrWhiteSpace(senderEmail) || string.IsNullOrWhiteSpace(senderPassword))
        {
            return OperationResult.Fail(
                "Verification email sender is not configured. Ask an Admin to set up Verification Email (SMTP) in Settings.");
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(18));

            var message = new MimeMessage();
            message.From.Add(new MailboxAddress("Sri Indira Marketing", senderEmail.Trim()));
            message.To.Add(new MailboxAddress(string.IsNullOrWhiteSpace(recipientName) ? toEmail : recipientName.Trim(), toEmail.Trim()));
            message.Subject = "Password Reset Verification Code - Sri Indira Marketing";
            message.Body = new TextPart("plain")
            {
                Text =
                    $"Hello {(string.IsNullOrWhiteSpace(recipientName) ? "User" : recipientName.Trim())},\n\n" +
                    $"Your password reset verification code is: {code}\n\n" +
                    "This code expires in 10 minutes. If you did not request a password reset, please ignore this email.\n\n" +
                    "— Sri Indira Marketing Ledger"
            };

            var socketOption = port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

            using var client = new SmtpClient();
            client.Timeout = 15000;
            await client.ConnectAsync(host, port, socketOption, timeoutCts.Token);
            await client.AuthenticateAsync(senderEmail.Trim(), senderPassword, timeoutCts.Token);
            await client.SendAsync(message, timeoutCts.Token);
            await client.DisconnectAsync(true, timeoutCts.Token);

            return OperationResult.Ok("Verification code sent to your email.");
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail($"Email request timed out while connecting to {host}:{port}. Check internet and SMTP settings.");
        }
        catch (AuthenticationException ex)
        {
            Logger.Error("SMTP authentication failed", ex);
            return OperationResult.Fail("Email authentication failed. Verify the SMTP sender email and app password.");
        }
        catch (SmtpCommandException ex)
        {
            Logger.Error("SMTP command error", ex);
            return OperationResult.Fail($"Email could not be sent ({ex.StatusCode}): {ex.Message}");
        }
        catch (SmtpProtocolException ex)
        {
            Logger.Error("SMTP protocol error", ex);
            return OperationResult.Fail($"Mail server protocol error: {ex.Message}");
        }
        catch (SocketException ex)
        {
            Logger.Error("SMTP socket error", ex);
            return OperationResult.Fail($"Could not reach mail server {host}:{port}: {ex.Message}");
        }
        catch (Exception ex)
        {
            Logger.Error("Unexpected email send error", ex);
            return OperationResult.Fail($"Unable to send verification email: {ex.Message}");
        }
    }

    private static string InferHostFromEmail(string? email)
    {
        if (!string.IsNullOrWhiteSpace(email) && email.Trim().EndsWith("@gmail.com", StringComparison.OrdinalIgnoreCase))
            return "smtp.gmail.com";

        return DefaultHost;
    }
}
