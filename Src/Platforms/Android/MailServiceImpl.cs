namespace LedgerAndroid.Src.Services
{
    using MailKit;
    using MailKit.Net.Imap;
    using MailKit.Security;
    using MimeKit;
    using LedgerAndroid.Src.Models;
    using LedgerAndroid.Src.Utility;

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
            var imap = new ImapClient();
            imap.Connect(_imapHost, _imapPort, _imapUseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None);
            imap.Authenticate(_imapUsername, _imapPassword);

            // Open Inbox and search for latest email with keyword "sales register"
            imap.Inbox.Open(FolderAccess.ReadOnly);
            var searchQuery = MailKit.Search.SearchQuery.SubjectContains("sales register");
            var uids = imap.Inbox.Search(searchQuery);

            if (uids.Count == 0)
            {
                return null;
            }

            // Get the latest email (highest UID)
            var latestUid = uids.OrderByDescending(x => x).First();
            var message = imap.Inbox.GetMessage(latestUid);

            // Look for attachments with .xlsx extension
            var xlsxAttachment = message.Attachments
                .OfType<MimePart>()
                .FirstOrDefault(a => a.ContentType.MediaType == "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");

            if (xlsxAttachment == null)
            {
                return null;
            }

            // Download the attachment stream
            var stream = new MemoryStream();
            await xlsxAttachment.Content.DecodeToAsync(stream, ct);
            stream.Position = 0;

            return stream;
        }

        public async Task<bool> TestConnectionAsync(CancellationToken ct = default)
        {
            try
            {
                using var imap = new ImapClient();
                imap.Connect(_imapHost, _imapPort, _imapUseSsl ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.None);
                imap.Authenticate(_imapUsername, _imapPassword);
                imap.Disconnect(false);

                return true;
            }
            catch
            {
                return false;
            }
        }

        public Task<OperationResult> SendVerificationCodeAsync(string toEmail, string recipientName, string code, CancellationToken ct = default)
            => Task.FromResult(OperationResult.Fail("Verification emails require Central Hub configuration in Settings."));
    }
}