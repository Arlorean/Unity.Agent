using System;
using System.Collections.Generic;
using System.Text;

namespace UnityAgent
{
    public abstract class StreamEvent
    {
        /// <summary>True when the event comes from a sub-agent (parent_tool_use_id is set).</summary>
        public bool IsSubagent;
    }

    public sealed class PluginInfo
    {
        public string Name;
        public string Source;
    }

    public sealed class InitEvent : StreamEvent
    {
        public string SessionId;
        public string Model;
        public string ApiKeySource;
        public string Version;
        public List<string> Tools = new List<string>();
        public List<PluginInfo> Plugins = new List<PluginInfo>();

        public bool HasUnityPlugin
        {
            get
            {
                foreach (var p in Plugins)
                    if (string.Equals(p.Name, "unity", StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }
    }

    public sealed class TextDeltaEvent : StreamEvent
    {
        public string MessageId;
        public string Text;
    }

    public sealed class AssistantMessageEvent : StreamEvent
    {
        public string MessageId;
        public string Text;
        /// <summary>Error tag on the message, e.g. "billing_error" or "authentication_failed".</summary>
        public string Error;
    }

    public sealed class ToolUseEvent : StreamEvent
    {
        public string Id;
        public string Name;
        /// <summary>Friendly one-line description; never the raw tool input.</summary>
        public string Summary;
    }

    public sealed class ToolResultEvent : StreamEvent
    {
        public string ToolUseId;
        public bool Ok;
        /// <summary>First part of the result text, for error detection only (never shown).</summary>
        public string Snippet;
    }

    public sealed class ApiRetryEvent : StreamEvent
    {
        public int Attempt;
        public int MaxRetries;
        public string Error;
        /// <summary>The HTTP status the API answered with, or null when there was no answer at all.</summary>
        public int? HttpStatus;
        /// <summary>True when the request was sent but nothing came back in time.</summary>
        public bool NoResponse;

        /// <summary>True when the API couldn't be reached, as opposed to it answering with an error.</summary>
        public bool IsConnectionProblem => HttpStatus == null;
    }

    /// <summary>A request is on its way to the API.</summary>
    public sealed class RequestingEvent : StreamEvent
    {
    }

    /// <summary>The API has started to answer.</summary>
    public sealed class ReplyStartedEvent : StreamEvent
    {
    }

    /// <summary>The model has started a stretch of thinking (the thoughts themselves aren't kept).</summary>
    public sealed class ThinkingEvent : StreamEvent
    {
    }

    public sealed class ResultEvent : StreamEvent
    {
        public string SessionId;
        public bool IsError;
        public string Subtype;
        public double? CostUsd;
        public string ResultText;
        public List<string> Errors = new List<string>();
        public int PermissionDenials;
        /// <summary>What was refused: "Tool: command or input" (shortened).</summary>
        public List<string> Denials = new List<string>();
        public long InputTokens = -1;
        public long OutputTokens = -1;
        public long CacheReadTokens;
        public long CacheCreationTokens;
        public long ApiMs = -1;
        public long DurationMs = -1;
        public int NumTurns;
    }

    /// <summary>
    /// Turns Claude Code stream-json output into typed events. Only complete lines are parsed;
    /// unknown event types are ignored (and reported via <see cref="UnknownType"/>).
    /// </summary>
    public sealed class StreamJsonParser
    {
        readonly StringBuilder m_Pending = new StringBuilder();

        /// <summary>Raised for event types we don't handle (for logging).</summary>
        public event Action<string> UnknownType;

        /// <summary>Feeds a chunk of text that may end mid-line. Returns events for completed lines.</summary>
        public List<StreamEvent> Feed(string chunk)
        {
            var events = new List<StreamEvent>();
            if (string.IsNullOrEmpty(chunk)) return events;
            m_Pending.Append(chunk);
            while (true)
            {
                int nl = IndexOf(m_Pending, '\n');
                if (nl < 0) break;
                var line = m_Pending.ToString(0, nl);
                m_Pending.Remove(0, nl + 1);
                ParseLine(line, events);
            }
            return events;
        }

        /// <summary>Text received after the last newline (not yet parsed).</summary>
        public string PendingText => m_Pending.ToString();

        public void Reset() => m_Pending.Length = 0;

        static int IndexOf(StringBuilder sb, char c)
        {
            for (int i = 0; i < sb.Length; i++) if (sb[i] == c) return i;
            return -1;
        }

        public List<StreamEvent> ParseLine(string line)
        {
            var list = new List<StreamEvent>();
            ParseLine(line, list);
            return list;
        }

        void ParseLine(string line, List<StreamEvent> events)
        {
            line = line.Trim();
            if (line.Length == 0) return;
            if (!Json.TryParse(line, out var root) || !(root is Dictionary<string, object> obj))
            {
                UnknownType?.Invoke("(unparseable line)");
                return;
            }

            var type = Json.Str(obj, "type");
            bool sub = !string.IsNullOrEmpty(Json.Str(obj, "parent_tool_use_id"));
            switch (type)
            {
                case "system":
                    ParseSystem(obj, events, sub);
                    break;
                case "stream_event":
                    ParseStreamEvent(obj, events, sub);
                    break;
                case "assistant":
                    ParseAssistant(obj, events, sub);
                    break;
                case "user":
                    ParseUser(obj, events, sub);
                    break;
                case "result":
                    events.Add(ParseResult(obj));
                    break;
                case "rate_limit_event":
                    break; // informational
                default:
                    UnknownType?.Invoke(type ?? "(no type)");
                    break;
            }
        }

        void ParseSystem(Dictionary<string, object> obj, List<StreamEvent> events, bool sub)
        {
            var subtype = Json.Str(obj, "subtype");
            if (subtype == "init")
            {
                var init = new InitEvent
                {
                    SessionId = Json.Str(obj, "session_id"),
                    Model = Json.Str(obj, "model"),
                    ApiKeySource = Json.Str(obj, "apiKeySource"),
                    Version = Json.Str(obj, "claude_code_version"),
                    IsSubagent = sub,
                };
                var tools = Json.Arr(obj, "tools");
                if (tools != null) foreach (var t in tools) if (t is string s) init.Tools.Add(s);
                var plugins = Json.Arr(obj, "plugins");
                if (plugins != null)
                    foreach (var p in plugins)
                        init.Plugins.Add(new PluginInfo { Name = Json.Str(p, "name"), Source = Json.Str(p, "source") });
                events.Add(init);
            }
            else if (subtype == "api_retry")
            {
                events.Add(new ApiRetryEvent
                {
                    Attempt = (int)(Json.Num(obj, "attempt") ?? 0),
                    MaxRetries = (int)(Json.Num(obj, "max_retries") ?? 0),
                    Error = Json.Str(obj, "error"),
                    HttpStatus = (int?)Json.Num(obj, "error_status"),
                    NoResponse = Json.Obj(obj, "no_response") != null,
                    IsSubagent = sub,
                });
            }
            else if (subtype == "status" && Json.Str(obj, "status") == "requesting")
            {
                events.Add(new RequestingEvent { IsSubagent = sub });
            }
            // plugin_install, hook_* and others are informational.
        }

        static void ParseStreamEvent(Dictionary<string, object> obj, List<StreamEvent> events, bool sub)
        {
            var ev = Json.Obj(obj, "event");
            switch (Json.Str(ev, "type"))
            {
                case "message_start":
                    events.Add(new ReplyStartedEvent { IsSubagent = sub });
                    break;
                case "content_block_start" when Json.Str(Json.Obj(ev, "content_block"), "type") == "thinking":
                    events.Add(new ThinkingEvent { IsSubagent = sub });
                    break;
                case "content_block_delta":
                    ParseDelta(obj, ev, events, sub);
                    break;
            }
        }

        static void ParseDelta(Dictionary<string, object> obj, Dictionary<string, object> ev, List<StreamEvent> events, bool sub)
        {
            var delta = Json.Obj(ev, "delta");
            if (delta == null || Json.Str(delta, "type") != "text_delta") return;
            var text = Json.Str(delta, "text");
            if (string.IsNullOrEmpty(text)) return;
            events.Add(new TextDeltaEvent
            {
                MessageId = Json.Str(obj, "api_message_id"),
                Text = text,
                IsSubagent = sub,
            });
        }

        static void ParseAssistant(Dictionary<string, object> obj, List<StreamEvent> events, bool sub)
        {
            var msg = Json.Obj(obj, "message");
            var error = Json.Str(obj, "error");
            var messageId = Json.Str(msg, "id");
            var content = Json.Arr(msg, "content");
            var text = new StringBuilder();
            if (content != null)
            {
                foreach (var block in content)
                {
                    var bt = Json.Str(block, "type");
                    if (bt == "text")
                    {
                        text.Append(Json.Str(block, "text"));
                    }
                    else if (bt == "tool_use" || bt == "server_tool_use")
                    {
                        var name = Json.Str(block, "name");
                        events.Add(new ToolUseEvent
                        {
                            Id = Json.Str(block, "id"),
                            Name = name,
                            Summary = FriendlyActivity.Describe(name, Json.Obj(block, "input")),
                            IsSubagent = sub,
                        });
                    }
                }
            }
            if (text.Length > 0 || error != null)
                events.Add(new AssistantMessageEvent { MessageId = messageId, Text = text.ToString(), Error = error, IsSubagent = sub });
        }

        static void ParseUser(Dictionary<string, object> obj, List<StreamEvent> events, bool sub)
        {
            var content = Json.Arr(Json.Obj(obj, "message"), "content");
            if (content == null) return;
            foreach (var block in content)
            {
                if (Json.Str(block, "type") != "tool_result") continue;
                events.Add(new ToolResultEvent
                {
                    ToolUseId = Json.Str(block, "tool_use_id"),
                    Ok = !Json.Bool(block, "is_error"),
                    Snippet = Snippet(block is Dictionary<string, object> d && d.TryGetValue("content", out var c) ? c : null),
                    IsSubagent = sub,
                });
            }
        }

        static string Snippet(object content)
        {
            string s = null;
            if (content is string str) s = str;
            else if (content is List<object> parts)
            {
                var sb = new StringBuilder();
                foreach (var p in parts) if (Json.Str(p, "type") == "text") sb.Append(Json.Str(p, "text")).Append('\n');
                s = sb.ToString();
            }
            if (s == null) return string.Empty;
            return s.Length > 500 ? s.Substring(0, 500) : s;
        }

        static ResultEvent ParseResult(Dictionary<string, object> obj)
        {
            var r = new ResultEvent
            {
                SessionId = Json.Str(obj, "session_id"),
                Subtype = Json.Str(obj, "subtype"),
                IsError = Json.Bool(obj, "is_error"),
                CostUsd = Json.Num(obj, "total_cost_usd"),
                ResultText = Json.Str(obj, "result"),
            };
            if (r.Subtype != null && r.Subtype != "success") r.IsError = true;
            var errors = Json.Arr(obj, "errors");
            if (errors != null) foreach (var e in errors) if (e != null) r.Errors.Add(e as string ?? Json.Serialize(e));
            var denials = Json.Arr(obj, "permission_denials");
            r.PermissionDenials = denials?.Count ?? 0;
            if (denials != null)
                foreach (var d in denials)
                {
                    var input = Json.Obj(d, "tool_input");
                    var what = Json.Str(input, "command") ?? Json.Str(input, "file_path") ?? Json.Str(input, "url") ?? (input != null ? Json.Serialize(input) : "");
                    if (what.Length > 600) what = what.Substring(0, 600) + "…";
                    r.Denials.Add((Json.Str(d, "tool_name") ?? "tool") + ": " + what);
                }
            var usage = Json.Obj(obj, "usage");
            if (usage != null)
            {
                r.InputTokens = (long)(Json.Num(usage, "input_tokens") ?? -1);
                r.OutputTokens = (long)(Json.Num(usage, "output_tokens") ?? -1);
                r.CacheReadTokens = (long)(Json.Num(usage, "cache_read_input_tokens") ?? 0);
                r.CacheCreationTokens = (long)(Json.Num(usage, "cache_creation_input_tokens") ?? 0);
            }
            r.ApiMs = (long)(Json.Num(obj, "duration_api_ms") ?? -1);
            r.DurationMs = (long)(Json.Num(obj, "duration_ms") ?? -1);
            r.NumTurns = (int)(Json.Num(obj, "num_turns") ?? 0);
            return r;
        }
    }

    /// <summary>Maps tool calls to short, plain-language activity lines.</summary>
    public static class FriendlyActivity
    {
        public static string Describe(string toolName, Dictionary<string, object> input)
        {
            switch (toolName)
            {
                case "Read":
                case "Glob":
                case "Grep":
                case "LS":
                    return "Looking through project files…";
                case "Bash":
                case "PowerShell":
                {
                    var cmd = (Json.Str(input, "command") ?? string.Empty).TrimStart();
                    if (cmd.StartsWith("unity ", StringComparison.OrdinalIgnoreCase) || cmd.StartsWith("unity.exe", StringComparison.OrdinalIgnoreCase) || cmd == "unity")
                        return "Checking the scene in the Editor…";
                    if (cmd.StartsWith("git ", StringComparison.OrdinalIgnoreCase)) return DescribeGit(cmd);
                    return "Running a command…";
                }
                case "WebSearch":
                case "web_search":
                    return "Searching the web…";
                case "WebFetch":
                case "web_fetch":
                {
                    var url = (Json.Str(input, "url") ?? string.Empty).ToLowerInvariant();
                    return url.Contains("unity") ? "Reading Unity documentation…" : "Reading a web page…";
                }
                case "Skill":
                    return "Reading Unity documentation…";
                case "Edit":
                case "MultiEdit":
                case "Write":
                case "NotebookEdit":
                    return "Changing a file…";
                case "Task":
                case "Agent":
                    return "Asking a helper to look into it…";
                case "TodoWrite":
                case "ToolSearch":
                    return null; // internal bookkeeping, not worth showing
                default:
                    if (toolName != null && toolName.StartsWith("mcp__", StringComparison.Ordinal))
                        return "Using an Editor tool…";
                    return "Working…";
            }
        }

        static string DescribeGit(string command)
        {
            var words = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            switch (words.Length > 1 ? words[1] : string.Empty)
            {
                case "fetch": return "Getting the latest changes from git…";
                case "merge": return "Merging…";
                case "mergetool":
                case "checkout":
                case "add":
                case "rm": return "Settling the files to commit…";
                case "commit": return "Committing…";
                case "push": return "Pushing…";
                default: return "Checking git…";
            }
        }
    }
}
