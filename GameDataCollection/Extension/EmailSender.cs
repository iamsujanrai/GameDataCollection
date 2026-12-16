using System.Net.Mail;
using System.Net;
using System.Text;

namespace GameDataCollection.Extension
{
    public class EmailSender
    {
        public static void EmailSend(string emailTo, string subject, string body)
        {
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;

            MailMessage mail = new MailMessage
            {
                From = new MailAddress("info@aliyagaming.com"),
                Subject = subject,
                Body = body,
                IsBodyHtml = true
            };
            mail.To.Add(emailTo);

            SmtpClient smtp = new SmtpClient("mail.aliyagaming.com", 8889)
            {
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential("info@aliyagaming.com", "fuckthisshit!123"), // Replace this
                EnableSsl = false,
                Port = 8889
            };

            var what = $"to {Mask(emailTo)} | {HideCodes(subject)}";
            try
            {
                using (mail)
                using (smtp)
                    smtp.Send(mail);
                Log("sent   " + what);
            }
            catch (SmtpFailedRecipientException ex)
            {
                // Recipient refused (bad address, throttling)
                Log($"FAILED {what} | recipient {ex.StatusCode}: {ex.Message}");
            }
            catch (SmtpException ex)
            {
                // The mail server refused the email or couldn't be reached
                Log($"FAILED {what} | SMTP {ex.StatusCode}: {ex.Message} {ex.InnerException?.Message}");
            }
            catch (Exception ex)
            {
                Log($"FAILED {what} | {ex.GetType().Name}: {ex.Message}");
            }
        }

        // One line per email in App_Data/logs/email.log, so a missing email can be traced: "sent" means the
        // mail server accepted it (anything after that is up to the receiving side, e.g. spam filters).
        // App_Data isn't served to the web and deploys skip it.
        private static readonly object LogLock = new();

        private static void Log(string line)
        {
            Console.WriteLine(line);
            try
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "App_Data", "logs");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, "email.log");
                lock (LogLock)
                {
                    if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                        File.Move(path, path + ".old", overwrite: true);   // keep it small
                    File.AppendAllText(path, $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z {line}{Environment.NewLine}");
                }
            }
            catch { /* logging must never break sending */ }
        }

        private static string Mask(string email)
        {
            var at = email.IndexOf('@');
            return at < 0 ? "***" : email[..Math.Min(2, at)] + "***" + email[at..];
        }

        // Sign-up code emails have the code in the subject; don't write codes to the log
        private static string HideCodes(string subject) =>
            System.Text.RegularExpressions.Regex.Replace(subject ?? "", @"\d{4,}", "******");
        //public static void EmailSend(string emailTo,string subject, string body)
        //{
        //    System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
        //    //create the mail message 
        //    MailMessage mail = new MailMessage();

        //    //set the addresses 
        //    mail.From = new MailAddress("info@aliyagaming.com"); //IMPORTANT: This must be same as your smtp authentication address.
        //    mail.To.Add(emailTo);

        //    //set the content 
        //    mail.Subject = subject;
        //    mail.Body = body;
        //    mail.IsBodyHtml = true;
        //    //send the message 
        //    SmtpClient smtp = new SmtpClient("mail.aliyagaming.com", 8889);

        //    //IMPORANT:  Your smtp login email MUST be same as your FROM address. 
        //    NetworkCredential Credentials = new NetworkCredential("info@aliyagaming.com", "fuckthisshit!123");
        //    smtp.UseDefaultCredentials = false;
        //    smtp.Credentials = Credentials;
        //    smtp.Port = 8889;    //alternative port number is 8889/25
        //    smtp.EnableSsl = false;
        //    smtp.Send(mail);
        //}
        public static string RegisterTemplate(string name)
        {
            return $"Congratulations {name}, You have successfully registered on Aliya Lounge. You are now eligible for Monthly bonus and Many more. Terms and Conditions applied. Free free to text us on our Facebook page or Messenger if any confusion. Hope you have a wonderful here ❤️";
        }
        public static string AccountCreatedTemplate(string name, string email, string password, string? loginUrl)
        {
            return $@"<p>{WebUtility.HtmlEncode(RegisterTemplate(name))}</p>
<p>We have created an account for you. Use these details to log in:</p>
<p><strong>Username:</strong> {WebUtility.HtmlEncode(email)}<br/>
<strong>Password:</strong> {WebUtility.HtmlEncode(password)}</p>
<p><a href='{loginUrl}'>Log in here</a></p>
<p>Please keep this password safe and do not share it with anyone. You can change it any time from <strong>Change Password</strong> after logging in.</p>";
        }
        public static string PasswordResetByAdminTemplate(string name, string email, string password, string? loginUrl)
        {
            return $@"<p>Hi {WebUtility.HtmlEncode(name)},</p>
<p>Your Aliya Lounge password has been reset. Use these details to log in:</p>
<p><strong>Username:</strong> {WebUtility.HtmlEncode(email)}<br/>
<strong>Password:</strong> {WebUtility.HtmlEncode(password)}</p>
<p><a href='{loginUrl}'>Log in here</a></p>
<p>Please keep this password safe. You can change it any time from <strong>Change Password</strong> after logging in.</p>";
        }
        public static string PasswordResetTemplate(string name, string? resetUrl)
        {
            return $@"<p>Hi {WebUtility.HtmlEncode(name)},</p>
<p>We received a request to reset your Aliya Lounge password. Click the link below to choose a new password:</p>
<p><a href='{WebUtility.HtmlEncode(resetUrl)}'>Reset my password</a></p>
<p>This link expires in 24 hours. If you didn't ask to reset your password, you can ignore this email.</p>";
        }
        public static string VerifyCodeTemplate(string name, string code, string validFor)
        {
            return $@"<p>Hi {WebUtility.HtmlEncode(name)},</p>
<p>Use this code to verify your email and finish signing up for Aliya Lounge:</p>
<p style='font-size:28px;font-weight:bold;letter-spacing:6px;margin:16px 0;'>{WebUtility.HtmlEncode(code)}</p>
<p>The code expires in {validFor}. Don't share it with anyone — we will never ask you for it.</p>
<p>If you didn't sign up, you can ignore this email.</p>";
        }
        public static string RegisterVerify(string name)
        {
            return $"“{name}” have been successfully registered on Aliya Lounge.";
        }
    }
}
