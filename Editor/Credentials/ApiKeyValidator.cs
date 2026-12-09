using System.Threading.Tasks;
using UnityEngine.Networking;

namespace UnityAgent
{
    public enum KeyCheck { Valid, Invalid, NoCredit, NetworkError, Unexpected }

    public struct KeyCheckResult
    {
        public KeyCheck Outcome;
        public string Message;   // friendly, safe to show
        public string Details;   // for the log only
        public bool Ok => Outcome == KeyCheck.Valid;
    }

    /// <summary>Checks an API key with GET /v1/models, which costs no tokens.</summary>
    public static class ApiKeyValidator
    {
        public const string ModelsUrl = "https://api.anthropic.com/v1/models?limit=1";
        public const string AnthropicVersion = "2023-06-01";

        /// <summary>Must be called on the main thread (UnityWebRequest requirement); completes asynchronously.</summary>
        public static Task<KeyCheckResult> ValidateAsync(string key)
        {
            var tcs = new TaskCompletionSource<KeyCheckResult>();
            if (string.IsNullOrWhiteSpace(key))
            {
                tcs.SetResult(new KeyCheckResult { Outcome = KeyCheck.Invalid, Message = "Please paste a key first." });
                return tcs.Task;
            }

            var req = UnityWebRequest.Get(ModelsUrl);
            req.SetRequestHeader("x-api-key", key.Trim());
            req.SetRequestHeader("anthropic-version", AnthropicVersion);
            req.timeout = 20;
            var op = req.SendWebRequest();
            op.completed += _ =>
            {
                try { tcs.SetResult(Interpret(req.result, req.responseCode, req.error, req.downloadHandler?.text)); }
                finally { req.Dispose(); }
            };
            return tcs.Task;
        }

        public static KeyCheckResult Interpret(UnityWebRequest.Result result, long status, string error, string body)
        {
            var details = $"HTTP {status} {result} {error} {Truncate(body, 500)}";
            if (result == UnityWebRequest.Result.ConnectionError)
                return new KeyCheckResult { Outcome = KeyCheck.NetworkError, Message = "Couldn't reach Anthropic; check the internet connection.", Details = details };
            if (status == 200)
                return new KeyCheckResult { Outcome = KeyCheck.Valid, Message = "Key works.", Details = details };
            if (status == 401 || status == 403)
                return new KeyCheckResult
                {
                    Outcome = KeyCheck.Invalid,
                    Message = "That key didn't work. It may have been deleted in the Claude Console, or not copied in full. " +
                              "A key can only be copied when it's created, so you may need to create a new one.",
                    Details = details,
                };
            if (IsOutOfCredit(status, body))
                return new KeyCheckResult { Outcome = KeyCheck.NoCredit, Message = "The key works, but the AI budget has run out. Please tell " + AssistantPaths.SupportContact + ".", Details = details };
            return new KeyCheckResult { Outcome = KeyCheck.Unexpected, Message = "Couldn't check the key right now. Please try again in a minute.", Details = details };
        }

        public static bool IsOutOfCredit(long status, string body)
        {
            var b = (body ?? string.Empty).ToLowerInvariant();
            return status == 402 || b.Contains("credit balance") || b.Contains("billing_error") || b.Contains("spend_limit") || b.Contains("spend limit");
        }

        static string Truncate(string s, int n) => string.IsNullOrEmpty(s) || s.Length <= n ? s : s.Substring(0, n) + "...";
    }
}
