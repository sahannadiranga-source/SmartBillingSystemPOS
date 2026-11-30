using System;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace POSGardenia.Services
{
    public record TelegramChat(long Id, string Name);

    // The few Telegram Bot API calls the reports need. Error messages are plain words and never contain
    // the bot token (it is part of the web address, so the raw errors are not passed on).
    public static class TelegramClient
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        public static bool LooksLikeToken(string token) => Regex.IsMatch(token, @"^\d+:[A-Za-z0-9_-]{20,}$");

        // -----------------------------
        // The token is stored encrypted: only this Windows user on this computer can read it back.
        // -----------------------------
        public static string ProtectToken(string token) =>
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), null, DataProtectionScope.CurrentUser));

        // "" when there is no token, or it was saved on another computer / Windows user.
        public static string UnprotectToken(string stored)
        {
            if (string.IsNullOrWhiteSpace(stored))
                return "";

            try
            {
                return Encoding.UTF8.GetString(
                    ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser));
            }
            catch
            {
                return "";
            }
        }

        // -----------------------------
        // Calls
        // -----------------------------

        // text is sent in a fixed-width block so the amounts line up on the phone.
        public static async Task SendTableAsync(string token, long chatId, string text)
        {
            string escaped = text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

            using var content = new MultipartFormDataContent
            {
                { new StringContent(chatId.ToString()), "chat_id" },
                { new StringContent($"<pre>{escaped}</pre>", Encoding.UTF8), "text" },
                { new StringContent("HTML"), "parse_mode" }
            };

            await CallAsync(token, "sendMessage", content);
        }

        // caption = the lines shown under the file.
        public static async Task SendDocumentAsync(string token, long chatId, string filePath, string caption)
        {
            var file = new ByteArrayContent(await File.ReadAllBytesAsync(filePath));

            using var content = new MultipartFormDataContent
            {
                { new StringContent(chatId.ToString()), "chat_id" },
                { new StringContent(caption, Encoding.UTF8), "caption" },
                { file, "document", Path.GetFileName(filePath) }
            };

            await CallAsync(token, "sendDocument", content);
        }

        // The chat of the newest message sent to the bot (the owner pressing Start). null = nobody has written yet.
        public static async Task<TelegramChat?> FindLatestChatAsync(string token)
        {
            var result = await CallAsync(token, "getUpdates", null);
            TelegramChat? latest = null;

            foreach (var update in result.EnumerateArray())   // oldest first
            {
                if (!update.TryGetProperty("message", out var message) || !message.TryGetProperty("chat", out var chat))
                    continue;

                string Text(string name) => chat.TryGetProperty(name, out var value) ? value.GetString() ?? "" : "";

                string display = Text("title");                              // a group
                if (display == "")
                    display = $"{Text("first_name")} {Text("last_name")}".Trim();
                if (Text("username") != "")
                    display = $"{display} (@{Text("username")})".Trim();

                latest = new TelegramChat(chat.GetProperty("id").GetInt64(), display);
            }

            return latest;
        }

        private static async Task<JsonElement> CallAsync(string token, string method, HttpContent? content)
        {
            if (!LooksLikeToken(token))
                throw new InvalidOperationException("The bot token is not valid.");

            try
            {
                using var response = await Http.PostAsync($"https://api.telegram.org/bot{token}/{method}", content);
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());

                if (json.RootElement.GetProperty("ok").GetBoolean())
                    return json.RootElement.GetProperty("result").Clone();

                string reason = json.RootElement.TryGetProperty("description", out var description)
                    ? description.GetString() ?? ""
                    : "";

                throw new InvalidOperationException(reason == "Unauthorized"
                    ? "Telegram refused the bot token. Check it with @BotFather."
                    : "Telegram refused the request. " + reason);
            }
            catch (HttpRequestException)
            {
                throw new InvalidOperationException("Could not reach Telegram. Check the internet connection.");
            }
            catch (TaskCanceledException)
            {
                throw new InvalidOperationException("Telegram did not answer in time. Check the internet connection.");
            }
            catch (JsonException)
            {
                throw new InvalidOperationException("Telegram sent an answer that could not be read.");
            }
        }
    }
}
