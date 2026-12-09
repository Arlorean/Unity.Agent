using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine.Networking;

namespace UnityAgent
{
    /// <summary>A model as described by the Anthropic Models API.</summary>
    public sealed class ModelInfo
    {
        public string Id = "";
        public string DisplayName = "";
        /// <summary>Model family alias, e.g. "opus" (what Claude Code accepts as --model).</summary>
        public string Line = "";
        public DateTime Created;
        public long MaxInputTokens;
        public long MaxOutputTokens;
        public List<string> Efforts = new List<string>();
        public bool Deprecated;

        public string Describe()
        {
            var parts = new List<string> { Id };
            if (Created != DateTime.MinValue) parts.Add("released " + Created.ToLocalTime().ToString("d MMM yyyy", CultureInfo.CurrentCulture));
            if (MaxInputTokens > 0) parts.Add(Tokens(MaxInputTokens) + " token context");
            if (MaxOutputTokens > 0) parts.Add("up to " + Tokens(MaxOutputTokens) + " output tokens");
            if (Deprecated) parts.Add("deprecated");
            return string.Join(" · ", parts);
        }

        static string Tokens(long n) => n >= 1000000 && n % 1000000 == 0 ? (n / 1000000) + "M" : n >= 1000 ? (n / 1000) + "k" : n.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Model names, versions, limits and supported effort levels, read from GET /v1/models when the
    /// assistant window opens (free; uses the stored key) and cached in %LOCALAPPDATA%\AgentSessions\models.json
    /// for when the network is unavailable.
    /// </summary>
    public static class ModelCatalog
    {
        static List<ModelInfo> s_Models;
        static bool s_Fetching;

        public static event Action Changed;

        static string CacheFile => Path.Combine(SessionStore.Root, "models.json");

        /// <summary>All known models, newest first (from the API or its cache; empty if never fetched).</summary>
        public static IReadOnlyList<ModelInfo> Models
        {
            get
            {
                if (s_Models == null)
                {
                    s_Models = new List<ModelInfo>();
                    try { if (File.Exists(CacheFile)) s_Models = Parse(File.ReadAllText(CacheFile, Encoding.UTF8)); }
                    catch (Exception ex) { AssistantLog.Warn("Couldn't read the model cache: " + ex.Message); }
                }
                return s_Models;
            }
        }

        /// <summary>
        /// The newest model of each family, most capable family first (Fable, Opus, Sonnet, Haiku, then any others
        /// newest first): what the model menu offers.
        /// </summary>
        public static List<ModelInfo> Latest() =>
            Models.Where(m => !string.IsNullOrEmpty(m.Line)).GroupBy(m => m.Line).Select(g => g.OrderByDescending(m => m.Created).First())
                  .OrderBy(m => FamilyRank(m.Line)).ThenByDescending(m => m.Created).ToList();

        static int FamilyRank(string line)
        {
            int i = Array.IndexOf(AgentUserSettings.ModelAliases, (line ?? "").ToLowerInvariant());
            return i < 0 ? int.MaxValue : i;
        }

        /// <summary>The model a session value (family alias or full id) refers to, or null if unknown.</summary>
        public static ModelInfo Resolve(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var v = value.Trim();
            return Models.FirstOrDefault(m => string.Equals(m.Id, v, StringComparison.OrdinalIgnoreCase))
                   ?? Models.Where(m => string.Equals(m.Line, v, StringComparison.OrdinalIgnoreCase)).OrderByDescending(m => m.Created).FirstOrDefault();
        }

        /// <summary>"Claude Opus 5.5" when known, otherwise the value with a capital first letter.</summary>
        public static string DisplayName(string value) => Resolve(value)?.DisplayName ?? Capitalize(value);

        /// <summary>The exact model id to run for a session value (so what's shown is what runs).</summary>
        public static string RunId(string value) => Resolve(value)?.Id ?? value;

        /// <summary>Effort levels the model supports (from the API), or the standard levels when unknown.</summary>
        public static List<string> EffortsFor(string modelValue)
        {
            var m = Resolve(modelValue);
            return m != null && m.Efforts.Count > 0 ? m.Efforts : AgentUserSettings.Efforts.ToList();
        }

        public static string Capitalize(string s) => string.IsNullOrEmpty(s) ? s ?? "" : char.ToUpperInvariant(s[0]) + s.Substring(1);

        /// <summary>Fetches the model list in the background (main thread only; UnityWebRequest).</summary>
        public static void Refresh()
        {
            if (s_Fetching || !WindowsCredentialStore.TryGet(out var key)) return;
            s_Fetching = true;
            var req = UnityWebRequest.Get("https://api.anthropic.com/v1/models?limit=1000");
            req.SetRequestHeader("x-api-key", key);
            req.SetRequestHeader("anthropic-version", ApiKeyValidator.AnthropicVersion);
            req.timeout = 20;
            key = null;
            req.SendWebRequest().completed += _ =>
            {
                try
                {
                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        var text = req.downloadHandler.text;
                        var models = Parse(text);
                        if (models.Count > 0)
                        {
                            s_Models = models;
                            AssistantPaths.EnsureDir(SessionStore.Root);
                            File.WriteAllText(CacheFile, text, new UTF8Encoding(false));
                            Changed?.Invoke();
                        }
                    }
                    else AssistantLog.Info($"Model list not refreshed: HTTP {req.responseCode} {req.error}");
                }
                catch (Exception ex) { AssistantLog.Warn("Couldn't read the model list: " + ex.Message); }
                finally
                {
                    s_Fetching = false;
                    req.Dispose();
                }
            };
        }

        /// <summary>Parses a /v1/models response.</summary>
        public static List<ModelInfo> Parse(string json)
        {
            var list = new List<ModelInfo>();
            if (!Json.TryParse(json, out var root)) return list;
            var data = Json.Arr(root, "data");
            if (data == null) return list;
            foreach (var d in data)
            {
                var m = new ModelInfo
                {
                    Id = Json.Str(d, "id") ?? "",
                    DisplayName = Json.Str(d, "display_name") ?? "",
                    Line = Json.Str(d, "line") ?? "",
                    MaxInputTokens = (long)(Json.Num(d, "max_input_tokens") ?? 0),
                    MaxOutputTokens = (long)(Json.Num(d, "max_tokens") ?? 0),
                    Deprecated = !string.IsNullOrEmpty(Json.Str(d, "deprecated_at")),
                };
                if (string.IsNullOrEmpty(m.Id)) continue;
                if (string.IsNullOrEmpty(m.DisplayName)) m.DisplayName = m.Id;
                if (string.IsNullOrEmpty(m.Line)) m.Line = GuessLine(m.Id);
                DateTime.TryParse(Json.Str(d, "created_at"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out m.Created);
                var effort = Json.Obj(Json.Obj(d, "capabilities"), "effort");
                if (effort != null && Json.Bool(effort, "supported"))
                    foreach (var level in AgentUserSettings.Efforts)
                        if (Json.Bool(Json.Obj(effort, level), "supported")) m.Efforts.Add(level);
                list.Add(m);
            }
            return list.OrderByDescending(m => m.Created).ToList();
        }

        static string GuessLine(string id)
        {
            foreach (var alias in AgentUserSettings.ModelAliases)
                if (id.IndexOf(alias, StringComparison.OrdinalIgnoreCase) >= 0) return alias;
            return "";
        }
    }
}
