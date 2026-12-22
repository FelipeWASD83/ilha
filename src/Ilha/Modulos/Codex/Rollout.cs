using System;
using System.Buffers;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Ilha.Codex;

/// <summary>What a line of a rollout means to the island.</summary>
internal enum LineKind { Other, Meta, Context, TurnStarted, TurnFinished, TurnAborted, Call, Output, Passing }

/// <summary>What Codex is doing, as far as the island tells it.</summary>
internal enum CodexStep { Thinking, Command, WaitingCommand, Editing, Searching, Seeing, Drawing, Pausing, Agents, WaitingAgent, Computer, Tool }

/// <summary>What a call may want from the person before it goes on.</summary>
internal enum CodexAsks
{
    Nothing,
    /// <summary>A question: the turn stops until it is answered.</summary>
    Answer,
    /// <summary>A question left on the screen while Codex keeps working.</summary>
    LaterAnswer,
    /// <summary>More permissions: the turn stops until somebody says yes or no.</summary>
    Permission,
    /// <summary>A command outside the sandbox or a change to files: somebody may have to allow it, or it goes on by itself.</summary>
    Approval,
}

/// <summary>
/// One line of a Codex rollout (~/.codex/sessions/YYYY/MM/DD/rollout-*.jsonl), with only what the island needs: what
/// happened, when, in which folder and with which kind of tool. The conversation in it (messages, commands, outputs,
/// file contents) is walked over as bytes and never becomes a string here. The format is internal to Codex and changes
/// with it: every field is optional, and what is not known is "Other".
/// </summary>
internal sealed record RolloutLine
{
    /// <summary>A longer line (the output of a command, the instructions of the thread) is told by its beginning.</summary>
    public const int HEAD = 64 * 1024;
    /// <summary>An event written this many seconds after it happened is a copy.</summary>
    private const double COPIED = 5;

    public LineKind Kind { get; init; }
    /// <summary>When it happened, in seconds since 1970 (a turn copied into another thread keeps its own time).</summary>
    public double At { get; init; }
    public string Thread { get; init; } = "";
    public string Folder { get; init; } = "";
    /// <summary>A thread somebody opened to talk to (only in the thread's own line).</summary>
    public bool Personal { get; init; }
    /// <summary>When it asks for approval: untrusted, on-request, on-failure, never or granular.</summary>
    public string Policy { get; init; } = "";
    /// <summary>Who answers the approvals: the person ("user", or nothing in older versions) or a reviewer of its own.</summary>
    public string Reviewer { get; init; } = "";
    public string Turn { get; init; } = "";
    /// <summary>How long the turn took (0 = the line does not say).</summary>
    public double Seconds { get; init; }
    public bool Failed { get; init; }
    public string Call { get; init; } = "";
    public CodexStep Step { get; init; }
    public CodexAsks Asks { get; init; }

    /// <summary>One line, in memory from end to end. Null = not a line of a rollout.</summary>
    public static RolloutLine? Parse(ReadOnlySpan<byte> line)
    {
        if (line.Length <= HEAD) return Read(line, whole: true);
        var read = Read(line[..HEAD], whole: false);
        return read != null && NeedsAll(read) ? Read(line, whole: true) ?? read : read;
    }

    /// <summary>The beginning of a line that is too long to be read whole.</summary>
    public static RolloutLine? ParseHead(ReadOnlySpan<byte> head) => Read(head, whole: false);

    /// <summary>What matters in these comes after a text of any size.</summary>
    public static bool NeedsAll(RolloutLine line) => line.Kind is LineKind.Call or LineKind.TurnFinished;

    private struct Fields
    {
        public string? Line, Type, Id, Call, Name, Space, Turn, Folder, Policy, Reviewer, Source, ThreadSource;
        public bool Child, Failed, Escalated;
        public double At, From, To, Milliseconds;
        public CodexStep Inside;
    }

    private static RolloutLine? Read(ReadOnlySpan<byte> json, bool whole)
    {
        var f = new Fields();
        var r = new Utf8JsonReader(json, whole, default);
        try
        {
            if (!r.Read() || r.TokenType != JsonTokenType.StartObject) return null;
            while (r.Read() && r.TokenType == JsonTokenType.PropertyName)
            {
                if (r.ValueTextEquals("timestamp"u8))
                {
                    if (!r.Read()) break;
                    if (r.TokenType == JsonTokenType.String && r.TryGetDateTimeOffset(out var at)) f.At = at.ToUnixTimeMilliseconds() / 1000.0;
                }
                else if (r.ValueTextEquals("type"u8))
                {
                    if (!r.Read()) break;
                    f.Line = Word(ref r);
                }
                else if (r.ValueTextEquals("payload"u8))
                {
                    if (!r.Read() || !Payload(ref r, ref f)) break;
                }
                else if (!r.Read() || !r.TrySkip()) break;
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return null; }
        return Tell(f);
    }

    /// <summary>False = the text ended before the payload did.</summary>
    private static bool Payload(ref Utf8JsonReader r, ref Fields f)
    {
        if (r.TokenType != JsonTokenType.StartObject) return r.TrySkip();
        while (true)
        {
            if (!r.Read()) return false;
            if (r.TokenType != JsonTokenType.PropertyName) return true;
            if (r.ValueTextEquals("type"u8)) { if (!r.Read()) return false; f.Type = Word(ref r); }
            else if (r.ValueTextEquals("id"u8)) { if (!r.Read()) return false; f.Id = Word(ref r); }
            else if (r.ValueTextEquals("call_id"u8)) { if (!r.Read()) return false; f.Call = Word(ref r); }
            else if (r.ValueTextEquals("name"u8)) { if (!r.Read()) return false; f.Name = Word(ref r); }
            else if (r.ValueTextEquals("namespace"u8)) { if (!r.Read()) return false; f.Space = Word(ref r); }
            else if (r.ValueTextEquals("turn_id"u8)) { if (!r.Read()) return false; f.Turn = Word(ref r); }
            else if (r.ValueTextEquals("cwd"u8)) { if (!r.Read()) return false; f.Folder = Word(ref r); }
            else if (r.ValueTextEquals("approval_policy"u8)) { if (!r.Read()) return false; f.Policy = r.TokenType == JsonTokenType.StartObject ? "granular" : Word(ref r); }
            else if (r.ValueTextEquals("approvals_reviewer"u8)) { if (!r.Read()) return false; f.Reviewer = Word(ref r); }
            else if (r.ValueTextEquals("thread_source"u8)) { if (!r.Read()) return false; f.ThreadSource = Word(ref r); }
            else if (r.ValueTextEquals("parent_thread_id"u8)) { if (!r.Read()) return false; f.Child = r.TokenType == JsonTokenType.String; }
            else if (r.ValueTextEquals("source"u8))
            {
                // a word ("cli", "vscode") or an object with one key ({"subagent": ...}, {"custom": "..."})
                if (!r.Read()) return false;
                if (r.TokenType == JsonTokenType.StartObject)
                {
                    var inside = r;
                    if (inside.Read() && inside.TokenType == JsonTokenType.PropertyName) f.Source = Word(ref inside);
                }
                else f.Source = Word(ref r);
            }
            else if (r.ValueTextEquals("error"u8)) { if (!r.Read()) return false; f.Failed = r.TokenType != JsonTokenType.Null; }
            else if (r.ValueTextEquals("started_at"u8)) { if (!r.Read()) return false; f.From = Number(ref r); }
            else if (r.ValueTextEquals("completed_at"u8)) { if (!r.Read()) return false; f.To = Number(ref r); }
            else if (r.ValueTextEquals("duration_ms"u8)) { if (!r.Read()) return false; f.Milliseconds = Number(ref r); }
            else if (r.ValueTextEquals("input"u8) || r.ValueTextEquals("arguments"u8))
            {
                if (!r.Read()) return false;
                if (r.TokenType == JsonTokenType.String)
                {
                    // two questions about the bytes, and the text itself goes nowhere
                    f.Escalated = r.ValueSpan.IndexOf("require_escalated"u8) >= 0;
                    f.Inside = FirstTool(r.ValueSpan);
                }
            }
            else if (!r.Read()) return false;
            if (!r.TrySkip()) return false;
        }
    }

    private static string Word(ref Utf8JsonReader r) =>
        r.TokenType is JsonTokenType.String or JsonTokenType.PropertyName && r.ValueSpan.Length <= 2048 ? r.GetString() ?? "" : "";

    private static double Number(ref Utf8JsonReader r) => r.TokenType == JsonTokenType.Number && r.TryGetDouble(out var n) ? n : 0;

    private static RolloutLine Tell(in Fields f)
    {
        var line = new RolloutLine { At = f.At };
        switch (f.Line)
        {
            case "session_meta":
                return line with
                {
                    Kind = LineKind.Meta, Thread = f.Id ?? "", Folder = f.Folder ?? "",
                    Personal = IsPersonal(f.Source ?? "", f.ThreadSource ?? "", f.Child),
                };
            case "turn_context":
                return line with { Kind = LineKind.Context, Turn = f.Turn ?? "", Folder = f.Folder ?? "", Policy = f.Policy ?? "", Reviewer = f.Reviewer ?? "" };
            case "event_msg":
                var kind = f.Type switch
                {
                    "task_started" or "turn_started" => LineKind.TurnStarted,
                    "task_complete" or "turn_complete" => LineKind.TurnFinished,
                    "turn_aborted" => LineKind.TurnAborted,
                    _ => LineKind.Other,
                };
                if (kind == LineKind.Other) return line;
                // a fork writes the turns of the other thread again, now: what counts is when they were (to the second)
                double own = kind == LineKind.TurnStarted ? f.From : f.To;
                if (own > 0 && f.At - own > COPIED) line = line with { At = own };
                double seconds = f.Milliseconds > 0 ? f.Milliseconds / 1000 : f.From > 0 && f.To > f.From ? f.To - f.From : 0;
                return line with { Kind = kind, Turn = f.Turn ?? "", Seconds = kind == LineKind.TurnStarted ? 0 : seconds, Failed = f.Failed };
            case "response_item":
                string name = f.Name ?? "", space = f.Space ?? "", call = f.Call ?? "";
                switch (f.Type)
                {
                    case "function_call" or "custom_tool_call" or "local_shell_call" or "tool_search_call":
                        var step = f.Type == "local_shell_call" ? CodexStep.Command : StepOf(space, name, f.Inside);
                        // with no id its output could not be told from another one
                        if (call.Length == 0) return line with { Kind = LineKind.Passing, Step = step };
                        return line with
                        {
                            Kind = LineKind.Call, Call = call, Step = step,
                            Asks = name switch
                            {
                                "request_user_input" => CodexAsks.Answer,
                                "request_user_input_async" => CodexAsks.LaterAnswer,
                                "request_permissions" => CodexAsks.Permission,
                                _ => f.Escalated || name == "apply_patch" ? CodexAsks.Approval : CodexAsks.Nothing,
                            },
                        };
                    case "function_call_output" or "custom_tool_call_output" or "tool_search_output":
                        return line with { Kind = LineKind.Output, Call = call };
                    // these two are written when they are over
                    case "web_search_call": return line with { Kind = LineKind.Passing, Step = CodexStep.Searching };
                    case "image_generation_call": return line with { Kind = LineKind.Passing, Step = CodexStep.Drawing };
                }
                return line;
            default:
                return line;
        }
    }

    /// <summary>
    /// A thread somebody opened to talk to. It is Codex's own rule for what can be unread (no source, "user", or a chat its
    /// agent opened for the person), plus the side chat of the terminal. Out: the agents another thread called, reviews,
    /// memory, titles, and what a program runs ("codex exec", MCP; like "claude -p", it would be an alert for every run).
    /// </summary>
    internal static bool IsPersonal(string source, string threadSource, bool child)
    {
        if (source is "exec" or "mcp" or "subagent" or "internal") return false;
        // older versions do not say the thread's source, but a parent already tells an agent
        return threadSource.Length == 0 ? !child : threadSource is "user" or "agent_created_thread" or "tui_side_chat";
    }

    /// <summary>The step of a tool. `inside`: for "exec" (code that calls the other tools), the first tool in its code.</summary>
    internal static CodexStep StepOf(string space, string name, CodexStep inside)
    {
        if (space.StartsWith("mcp__", StringComparison.Ordinal) || name.StartsWith("mcp__", StringComparison.Ordinal))
            return (space + name).Contains("cua", StringComparison.Ordinal) || (space + name).Contains("computer", StringComparison.Ordinal) ? CodexStep.Computer : CodexStep.Tool;
        switch (space)
        {
            case "collaboration": return name == "wait_agent" ? CodexStep.WaitingAgent : CodexStep.Agents;
            case "clock": return name == "sleep" ? CodexStep.Pausing : CodexStep.Thinking;
            case "web": return CodexStep.Searching;
            case "imagegen": return CodexStep.Drawing;
        }
        return name switch
        {
            "exec" => inside,
            "exec_command" or "shell" or "shell_command" or "local_shell" or "container.exec" => CodexStep.Command,
            "wait" or "write_stdin" => CodexStep.WaitingCommand,
            "apply_patch" => CodexStep.Editing,
            "web_search" or "web__run" => CodexStep.Searching,
            "view_image" => CodexStep.Seeing,
            "sleep" => CodexStep.Pausing,
            "wait_agent" => CodexStep.WaitingAgent,
            "spawn_agent" or "send_input" or "resume_agent" or "close_agent" or "send_message" or "followup_task" or "list_agents" => CodexStep.Agents,
            // over at once, or told as a question and not as a step
            "update_plan" or "send_message_to_user_async" or "send_user_message_async"
                or "request_user_input" or "request_user_input_async" or "request_permissions" => CodexStep.Thinking,
            _ => CodexStep.Tool,
        };
    }

    // the longer of two names that begin alike comes first
    private static readonly (byte[] Name, CodexStep Step)[] ToolsInCode =
    {
        ("exec_command"u8.ToArray(), CodexStep.Command), ("shell_command"u8.ToArray(), CodexStep.Command),
        ("write_stdin"u8.ToArray(), CodexStep.WaitingCommand), ("apply_patch"u8.ToArray(), CodexStep.Editing),
        ("web__run"u8.ToArray(), CodexStep.Searching), ("web_search"u8.ToArray(), CodexStep.Searching),
        ("view_image"u8.ToArray(), CodexStep.Seeing), ("imagegen__"u8.ToArray(), CodexStep.Drawing),
        ("clock__sleep"u8.ToArray(), CodexStep.Pausing),
        ("collaboration__wait_agent"u8.ToArray(), CodexStep.WaitingAgent), ("collaboration__"u8.ToArray(), CodexStep.Agents),
        ("wait_agent"u8.ToArray(), CodexStep.WaitingAgent), ("spawn_agent"u8.ToArray(), CodexStep.Agents),
        ("mcp__cua"u8.ToArray(), CodexStep.Computer), ("mcp__"u8.ToArray(), CodexStep.Tool),
    };

    /// <summary>The first tool a piece of code calls. Code that names none (it may run a piece stored before) is a command.</summary>
    private static CodexStep FirstTool(ReadOnlySpan<byte> code)
    {
        int first = int.MaxValue;
        var step = CodexStep.Command;
        foreach (var (name, s) in ToolsInCode)
        {
            int i = code.IndexOf(name);
            if (i < 0 || i >= first) continue;
            first = i;
            step = s;
        }
        return step;
    }

    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// The project shown for a folder: its last name. Empty = no project. The Codex app gives a chat with no project a
    /// folder of its own, Documents\Codex\(date)\(name), and that name comes from what the person wrote: it is not shown.
    /// </summary>
    internal static string ProjectOf(string folder)
    {
        string f = folder.TrimEnd('\\', '/');
        if (f.Length == 0 || f.EndsWith(':') || string.Equals(f, Home, StringComparison.OrdinalIgnoreCase)) return "";
        var names = f.Split('\\', '/');
        for (int i = names.Length - 1; i > 0 && i >= names.Length - 2; i--)
            if (string.Equals(names[i - 1], "Codex", StringComparison.OrdinalIgnoreCase)
                && DateTime.TryParseExact(names[i], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)) return "";
        return names[^1];
    }
}

/// <summary>
/// Reads the rollout of a thread as it grows: whose thread it is, the end of what is already there (back to where the
/// last turn began, never the whole file) and from then on only what is new.
/// </summary>
internal sealed class RolloutFile
{
    private const int FIRST_LOOK = 256 * 1024, FARTHEST = 4 * 1024 * 1024, PIECE = 128 * 1024;

    private readonly string _path;
    private bool _begun;
    // where the line being read begins, and up to where its end was looked for
    private long _line, _seen;

    public RolloutFile(string path) => _path = path;

    /// <summary>The lines since the last call. Throws like any reading of a file does.</summary>
    public List<RolloutLine> Read()
    {
        var lines = new List<RolloutLine>();
        // Codex keeps it open for writing, and may want to move or delete it
        using var file = File.OpenHandle(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        long length = RandomAccess.GetLength(file);
        // cut or written again from the start
        if (length < _seen) { _begun = false; _line = _seen = 0; }
        if (!_begun && !Begin(file, length, lines)) return lines;
        if (_seen >= length) return lines;
        var buffer = ArrayPool<byte>.Shared.Rent((int)Math.Clamp(length - _seen, 4096, PIECE));
        try
        {
            while (_seen < length)
            {
                int n = RandomAccess.Read(file, buffer, _seen);
                if (n <= 0) break;
                var piece = buffer.AsSpan(0, n);
                int from = 0;
                while (piece[from..].IndexOf((byte)'\n') is var i && i >= 0)
                {
                    long end = _seen + from + i;
                    Add(lines, _line >= _seen ? RolloutLine.Parse(piece[(int)(_line - _seen)..(from + i)]) : FromFile(file, _line, end));
                    _line = end + 1;
                    from += i + 1;
                }
                _seen += n;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        return lines;
    }

    private static void Add(List<RolloutLine> lines, RolloutLine? line)
    {
        if (line != null) lines.Add(line);
    }

    /// <summary>A line that did not fit in one piece.</summary>
    private static RolloutLine? FromFile(SafeFileHandle file, long from, long to)
    {
        var head = Bytes(file, from, (int)Math.Min(to - from, RolloutLine.HEAD));
        if (to - from <= RolloutLine.HEAD) return RolloutLine.Parse(head);
        var line = RolloutLine.ParseHead(head);
        return line != null && RolloutLine.NeedsAll(line) && to - from <= FARTHEST ? RolloutLine.Parse(Bytes(file, from, (int)(to - from))) ?? line : line;
    }

    private static byte[] Bytes(SafeFileHandle file, long from, int count)
    {
        var bytes = new byte[count];
        int got = 0;
        while (got < count && RandomAccess.Read(file, bytes.AsSpan(got), from + got) is var n && n > 0) got += n;
        return got == count ? bytes : bytes[..got];
    }

    /// <summary>The first look. False = not even the first line is there yet.</summary>
    private bool Begin(SafeFileHandle file, long length, List<RolloutLine> lines)
    {
        var head = Bytes(file, 0, (int)Math.Min(length, RolloutLine.HEAD));
        int end = head.AsSpan().IndexOf((byte)'\n');
        if (end < 0 && length <= head.Length) return false;
        Add(lines, end < 0 ? RolloutLine.ParseHead(head) : RolloutLine.Parse(head.AsSpan(0, end)));
        _begun = true;
        _line = _seen = end < 0 ? 0 : end + 1;
        if (length <= FIRST_LOOK)
        {
            // the first line is told already: with its end not found yet, it would come twice
            if (end < 0) SkipFirst(file, length);
            return true;
        }
        long after = _line;
        for (int size = FIRST_LOOK; ; size *= 4)
        {
            long start = Math.Max(after, length - size);
            var tail = Bytes(file, start, (int)(length - start));
            var found = new List<RolloutLine>();
            // the piece begins in the middle of a line, unless it begins where the first one ended
            int from = start > after || end < 0 ? tail.AsSpan().IndexOf((byte)'\n') + 1 : 0;
            bool cut = start > after || end < 0;
            if (cut && from == 0) from = tail.Length;
            int last = from;
            while (from < tail.Length && tail.AsSpan(from).IndexOf((byte)'\n') is var i && i >= 0)
            {
                Add(found, RolloutLine.Parse(tail.AsSpan(from, i)));
                from += i + 1;
                last = from;
            }
            bool turn = found.Exists(l => l.Kind is LineKind.TurnStarted or LineKind.TurnFinished or LineKind.TurnAborted);
            if (!turn && start > after && size < FARTHEST) continue;
            // no turn began or ended in all of this, and it is not the beginning of the file: it is the middle of one
            if (!turn && start > after && found.Count > 0) lines.Add(new RolloutLine { Kind = LineKind.TurnStarted, At = found[0].At });
            lines.AddRange(found);
            _line = start + last;
            _seen = length;
            return true;
        }
    }

    private void SkipFirst(SafeFileHandle file, long length)
    {
        var all = Bytes(file, 0, (int)length);
        int end = all.AsSpan().IndexOf((byte)'\n');
        // still being written: the next look finds its end and tells it again, which does no harm
        _line = _seen = end < 0 ? 0 : end + 1;
    }
}
