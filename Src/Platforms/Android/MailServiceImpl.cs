using System.Net.Mail;
using MailKit.Net.Imap;
using MailKit.Security;
using MimeKit;
using LedgerAndroid.Src.Models;
using LedgerAndroid.Src.Services;
using CancellationToken = System.Threading.CancellationToken;

public sealed class MailServiceImpl : IMailService
{
    private readonly string _imapHost;
    private readonly int _imapPort;
    private readonly bool _imapUseSsl;
    private readonly string _imapUsername;
    private readonly string _imapPassword;

    public MailServiceImpl(string imapUsername, string imapPassword)
    {
        _imapHost = "outlook.office365.com";
        _imapPort = 993;
        _imapUseSsl = true;
        _imapUsername = imapUsername;
        _imapPassword = imapPassword;
    }

    public async Task<Stream?> FetchLatestWorkbookAsync(CancellationToken ct = default)
    {
        Logger.Info($"Fetching latest workbook from IMAP: {_imapUsername}@{_imapHost}");

        try
        {
            using var imap = new ImapClient();
            imap.Connect(_imapHost, _imapPort, _imapUseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None);
            imap.Authenticate(_imapUsername, _imapPassword);

            // Search for latest email with keyword "sales register"
            var searchCriteria = SearchQuery.Contains("sales register");
            var uids = imap.Search(searchCriteria);

            if (uids.Length == 0)
            {
                Logger.Warning("No emails found with keyword 'sales register'");
                return null;
            }

            // Get the latest email (highest UID)
            var latestUid = uids.OrderByDescending(x => x).First();
            var message = imap.GetMessage(latestUid);

            // Look for attachments with .xlsx extension
            var xlsxAttachment = message.Attachments
                .OfType<MimePart>()
                .FirstOrDefault(a => a.ContentType.MediaType == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

            if (xlsxAttachment == null)
            {
                Logger.Warning("No .xlsx attachment found in latest email");
                return null;
            }

            // Download the attachment stream
            var stream = new MemoryStream();
            await xlsxAttachment.DecodeDataToStreamAsync(stream, ct);
            stream.Position = 0;

            Logger.Info($"Downloaded workbook from email UID {latestUid}, stream position {stream.Position}");
            return stream;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "IMAP fetch failed");
            return null;
        }
    }

    public async Task<bool> TestConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            using var imap = new ImapClient();
            imap.Connect(_imapHost, _imapPort, _imapUseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None);
            imap.Authenticate(_imapUsername, _imapPassword);
            imap.Disconnect(false);

            Logger.Info("IMAP connection test successful");
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error(ex, "IMAP connection test failed");
            return false;
        }
    }
}