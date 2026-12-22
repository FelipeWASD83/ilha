using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Ilha.Codex;

/// <summary>
/// `Ilha.exe --testar codex`: the lines, the reader, what each thread is doing, the watcher and the whole module against a
/// Codex folder made here that behaves like the real one, the look drawn into a picture, and a read-only look at the real
/// folder (which reports only counts).
/// </summary>
internal static class CodexTests
{
    private static readonly StringBuilder R = new();

    private static void Ok(bool good, string what, object? got = null) =>
        R.AppendLine((good ? "ok      " : "FALHOU  ") + what + (good || got == null ? "" : ": " + got));

    public static string Run()
    {
        R.Clear();
        string language = Lang.Choice;
        Lang.Set("en");
        try
        {
            Block("lines", Lines);
            Block("threads worth showing", Personal);
            Block("steps", Steps);
            Block("projects", Projects);
            Block("reader", Reader);
            Block("turns", Turns);
            Block("needs the person", Person);
            Block("approvals", Approvals);
            Block("several threads", Several);
            Block("programs", Programs);
            Block("watcher", Watcher);
            Block("module", Module);
            Block("words", Words);
            Block("look", Look);
            Block("real folder", RealFolder);
        }
        finally { Lang.Set(language); }
        return R.ToString().TrimEnd();
    }

    private static void Block(string name, Action test)
    {
        try { test(); }
        catch (Exception e) { R.AppendLine($"FALHOU  {name}: {e.GetType().Name}: {e.Message} {e.StackTrace?.Split('\n').FirstOrDefault()?.Trim()}"); }
    }

    // ------------------------------------------------------------------ lines like Codex's, keys in its order

    private const string ID = "019b44d2-7a10-7c3e-9f21-5b8c6d7e8f90", SECRET = "SECRET words of the conversation";
    private const string PROJECT = @"C:\work\demo";

    private static string Q(string s) => JsonSerializer.Serialize(s);

    private static string Line(double t, string type, string payload)
    {
        string time = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(t * 1000)).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        return $"{{\"timestamp\":\"{time}\",\"ordinal\":7,\"type\":\"{type}\",\"payload\":{{{payload}}}}}";
    }

    private static string Meta(double t, string id = ID, string folder = PROJECT, string source = "\"vscode\"", string more = "\"thread_source\":\"user\",", int instructions = 100) =>
        Line(t, "session_meta", $"\"session_id\":\"{id}\",\"id\":\"{id}\",\"cwd\":{Q(folder)},\"originator\":\"Codex Desktop\",\"source\":{source},{more}\"base_instructions\":{{\"text\":\"{SECRET}{new string('x', instructions)}\"}}");

    private static string Context(double t, string policy = "\"on-request\"", string reviewer = "user", string folder = PROJECT) =>
        Line(t, "turn_context", $"\"turn_id\":\"t\",\"root_turn_id\":\"t\",\"cwd\":{Q(folder)},\"approval_policy\":{policy},\"approvals_reviewer\":\"{reviewer}\",\"model\":\"gpt-5.6\"");

    private static string Started(double t, string turn, double? really = null) =>
        Line(t, "event_msg", $"\"type\":\"task_started\",\"turn_attribution\":null,\"turn_id\":\"{turn}\",\"root_turn_id\":\"{turn}\",\"started_at\":{(long)(really ?? t)},\"model_context_window\":258400");

    private static string Finished(double t, string turn, double seconds, bool error = false, int words = 10) =>
        Line(t, "event_msg", $"\"type\":\"task_complete\",\"root_turn_id\":\"{turn}\",\"turn_id\":\"{turn}\",\"last_agent_message\":\"{SECRET}{new string('x', words)}\",{(error ? "\"error\":{\"message\":\"" + SECRET + "\"}," : "")}\"started_at\":{(long)(t - seconds)},\"completed_at\":{(long)t},\"duration_ms\":{(long)(seconds * 1000)}");

    private static string Aborted(double t, string turn) =>
        Line(t, "event_msg", $"\"type\":\"turn_aborted\",\"root_turn_id\":\"{turn}\",\"turn_id\":\"{turn}\",\"reason\":\"interrupted\",\"started_at\":{(long)t - 5}");

    private static string Function(double t, string call, string name, string arguments = "{}", string space = "") =>
        Line(t, "response_item", $"\"type\":\"function_call\",\"encrypted_content\":null,\"status\":\"completed\",\"id\":\"fc_1\",\"name\":\"{name}\",{(space.Length > 0 ? $"\"namespace\":\"{space}\"," : "")}\"arguments\":{Q(arguments)},\"call_id\":\"{call}\"");

    /// <summary>Most of what Codex does today: a piece of code that calls the tools.</summary>
    private static string Code(double t, string call, string code) =>
        Line(t, "response_item", $"\"type\":\"custom_tool_call\",\"encrypted_content\":null,\"id\":\"ctc_1\",\"status\":\"completed\",\"call_id\":\"{call}\",\"name\":\"exec\",\"input\":{Q(code)}");

    private static string Output(double t, string call, int size = 10, string kind = "custom_tool_call_output") =>
        Line(t, "response_item", $"\"type\":\"{kind}\",\"id\":\"out_1\",\"call_id\":\"{call}\",\"output\":\"{SECRET}{new string('y', size)}\"");

    private static string Message(double t) => Line(t, "response_item", $"\"type\":\"message\",\"id\":\"msg_1\",\"role\":\"assistant\",\"content\":[{{\"type\":\"output_text\",\"text\":\"{SECRET}\"}}]");

    private const string RUN = "const r = await tools.exec_command({cmd: 'build'});", RUN_OUTSIDE = "await tools.exec_command({cmd: 'build', sandbox_permissions: 'require_escalated'});";

    private static RolloutLine? Parse(string line) => RolloutLine.Parse(Encoding.UTF8.GetBytes(line));

    private static void Lines()
    {
        var meta = Parse(Meta(100));
        Ok(meta is { Kind: LineKind.Meta, Personal: true, Thread: ID, Folder: PROJECT, At: 100 }, "the thread's own line: id, folder and time", meta);
        Ok(Parse(Started(100.25, "t1")) is { Kind: LineKind.TurnStarted, Turn: "t1", At: 100.25 }, "a turn begins", Parse(Started(100.25, "t1")));
        Ok(Parse(Finished(160, "t1", 59.5)) is { Kind: LineKind.TurnFinished, Turn: "t1", Seconds: 59.5, Failed: false }, "a turn ends, with how long it took", Parse(Finished(160, "t1", 59.5)));
        Ok(Parse(Finished(160, "t1", 59.5, error: true)) is { Kind: LineKind.TurnFinished, Failed: true }, "a turn ends in an error");
        Ok(Parse(Aborted(160, "t1")) is { Kind: LineKind.TurnAborted, Turn: "t1" }, "a turn is interrupted");
        Ok(Parse(Started(1, "t").Replace("task_started", "turn_started")) is { Kind: LineKind.TurnStarted } && Parse(Finished(9, "t", 5).Replace("task_complete", "turn_complete")) is { Kind: LineKind.TurnFinished }, "the newer names of the same events");
        Ok(Parse(Context(1, "\"never\"", "auto_review")) is { Kind: LineKind.Context, Policy: "never", Reviewer: "auto_review", Folder: PROJECT }, "who approves what, in the context of the turn");
        Ok(Parse(Context(1, "{\"granular\":{\"rules\":true}}")) is { Kind: LineKind.Context, Policy: "granular", Reviewer: "user" }, "a detailed policy is an object, and what comes after it is read");
        Ok(Parse(Code(1, "c1", RUN)) is { Kind: LineKind.Call, Call: "c1", Step: CodexStep.Command, Asks: CodexAsks.Nothing }, "a command");
        Ok(Parse(Code(1, "c1", RUN_OUTSIDE)) is { Kind: LineKind.Call, Asks: CodexAsks.Approval }, "a command that wants to run outside the sandbox");
        Ok(Parse(Function(1, "c1", "exec_command", "{\"cmd\":\"x\",\"sandbox_permissions\":\"require_escalated\"}")) is { Step: CodexStep.Command, Asks: CodexAsks.Approval }, "the same, called without code");
        Ok(Parse(Function(1, "c1", "request_user_input")) is { Asks: CodexAsks.Answer } && Parse(Function(1, "c1", "request_user_input_async")) is { Asks: CodexAsks.LaterAnswer }
            && Parse(Function(1, "c1", "request_permissions")) is { Asks: CodexAsks.Permission }, "questions and permission requests");
        Ok(Parse(Output(2, "c1")) is { Kind: LineKind.Output, Call: "c1" } && Parse(Output(2, "c2", kind: "function_call_output")) is { Kind: LineKind.Output, Call: "c2" }, "a call is over");
        Ok(Parse(Line(1, "response_item", "\"type\":\"web_search_call\",\"status\":\"completed\"")) is { Kind: LineKind.Passing, Step: CodexStep.Searching }, "a search is written when it is over");
        Ok(Parse(Message(1)) is { Kind: LineKind.Other } && Parse(Line(1, "event_msg", "\"type\":\"thread_settings_applied\"")) is { Kind: LineKind.Other }
            && Parse(Line(1, "something_new", "\"a\":{\"b\":[1,{\"c\":2}]}")) is { Kind: LineKind.Other }, "everything else is not news, also what does not exist yet");
        Ok(Parse("{\"payload\":{\"turn_id\":\"t9\",\"type\":\"task_started\"},\"type\":\"event_msg\",\"timestamp\":\"2026-12-22T10:00:00Z\"}") is { Kind: LineKind.TurnStarted, Turn: "t9", At: > 1e9 }, "the keys in another order");

        // a fork writes the turns of the other thread again, with the time of now on the line
        Ok(Parse(Started(5000, "t1", really: 1000)) is { At: 1000 }, "a copied turn keeps the time it had", Parse(Started(5000, "t1", really: 1000)));

        // any size
        var big = Parse(Meta(1, instructions: 200_000));
        Ok(big is { Kind: LineKind.Meta, Thread: ID, Personal: true }, "200 KB of instructions after what matters", big?.Kind);
        Ok(Parse(Output(1, "c1", 3_000_000)) is { Kind: LineKind.Output, Call: "c1" }, "3 MB of output");
        Ok(Parse(Finished(100, "t1", 50, error: true, words: 200_000)) is { Kind: LineKind.TurnFinished, Failed: true, Seconds: 50 }, "the error and the time that come after 200 KB of answer");
        Ok(Parse(Code(1, "c1", "/*" + new string('z', 200_000) + "*/" + RUN_OUTSIDE)) is { Kind: LineKind.Call, Asks: CodexAsks.Approval }, "what comes after 200 KB of code");

        foreach (string broken in new[] { "", "   ", "{", "[1,2]", "\"text\"", "null", "not json", "{\"timestamp\":5,\"type\":7,\"payload\":[]}", "{\"type\":\"event_msg\",\"payload\":null}", "{\"type\":\"response_item\",\"payload\":{\"type\":\"function_call\"}}" })
            if (Parse(broken) is { Kind: not LineKind.Other and not LineKind.Passing } l) Ok(false, "a line that says nothing", broken + " -> " + l.Kind);
        string whole = Finished(160, "t1", 59.5);
        bool calm = true;
        for (int i = 0; i < whole.Length; i++) calm &= Parse(whole[..i]) is null or { Failed: false };
        Ok(calm, "broken lines, and one cut at every point: nothing thrown, nothing invented");

        var all = new[] { Meta(1), Context(1), Started(1, "t"), Finished(9, "t", 5, true), Code(1, "c", RUN + SECRET), Function(1, "c", "wait", SECRET), Output(1, "c"), Message(1) }.Select(Parse).ToList();
        Ok(all.All(l => l != null && !l.ToString().Contains("SECRET")), "no word of the conversation is kept, from any line");
    }

    private static void Personal()
    {
        foreach (var (source, thread, child, shown, what) in new[]
        {
            ("cli", "", false, true, "a terminal of an older version"), ("vscode", "user", false, true, "the app"), ("cli", "user", false, true, "a terminal"),
            ("vscode", "agent_created_thread", true, true, "a chat an agent opened for the person"), ("cli", "tui_side_chat", true, true, "the side chat of the terminal"),
            ("vscode", "user", true, true, "a fork made by the person"), ("exec", "", false, false, "codex exec"), ("mcp", "user", false, false, "an MCP client"),
            ("subagent", "", true, false, "an agent called by another"), ("vscode", "subagent", true, false, "the same, told by the thread's source"),
            ("vscode", "", true, false, "a child in an older version"), ("internal", "", false, false, "Codex's own errands"), ("vscode", "automation", false, false, "something that is not a conversation"),
        })
            Ok(RolloutLine.IsPersonal(source, thread, child) == shown, (shown ? "shown: " : "not shown: ") + what);
        Ok(Parse(Meta(1, source: "{\"subagent\":{\"thread_spawn\":{\"parent_thread_id\":\"x\",\"depth\":1}}}", more: "")) is { Personal: false }, "a source that is an object: an agent");
        Ok(Parse(Meta(1, source: "{\"custom\":\"some-editor\"}", more: "")) is { Personal: true }, "a source that is an object: another program somebody talks through");
        Ok(Parse(Meta(1, more: "\"parent_thread_id\":\"019b44d2-0000-7000-8000-000000000000\",")) is { Personal: false }, "a parent and no thread source");
        Ok(Parse(Meta(1, more: "\"forked_from_id\":\"x\",\"parent_thread_id\":null,")) is { Personal: true }, "a parent that is null is no parent");
    }

    private static void Steps()
    {
        var bad = new List<string>();
        foreach (var (space, name, step) in new[]
        {
            ("", "exec_command", CodexStep.Command), ("", "shell", CodexStep.Command), ("", "wait", CodexStep.WaitingCommand), ("", "write_stdin", CodexStep.WaitingCommand),
            ("", "apply_patch", CodexStep.Editing), ("", "web_search", CodexStep.Searching), ("web", "run", CodexStep.Searching), ("", "view_image", CodexStep.Seeing),
            ("imagegen", "imagegen", CodexStep.Drawing), ("clock", "sleep", CodexStep.Pausing), ("clock", "now", CodexStep.Thinking), ("collaboration", "spawn_agent", CodexStep.Agents),
            ("collaboration", "wait_agent", CodexStep.WaitingAgent), ("", "spawn_agent", CodexStep.Agents), ("mcp__cua_repl", "js", CodexStep.Computer), ("mcp__docs", "search", CodexStep.Tool),
            ("", "mcp__docs__search", CodexStep.Tool), ("", "update_plan", CodexStep.Thinking), ("", "request_user_input", CodexStep.Thinking), ("", "a_tool_of_tomorrow", CodexStep.Tool),
        })
            if (RolloutLine.StepOf(space, name, CodexStep.Command) != step) bad.Add($"{space}/{name} = {RolloutLine.StepOf(space, name, CodexStep.Command)}");
        Ok(bad.Count == 0, "what each tool looks like from outside", string.Join(", ", bad));
        CodexStep Inside(string code) => Parse(Code(1, "c", code))!.Step;
        Ok(Inside(RUN) == CodexStep.Command && Inside("await tools.apply_patch(p); await tools.exec_command({});") == CodexStep.Editing
            && Inside("await tools.web__run({})") == CodexStep.Searching && Inside("await tools.write_stdin({})") == CodexStep.WaitingCommand
            && Inside("await tools.mcp__cua__click()") == CodexStep.Computer && Inside("await tools.mcp__docs__get()") == CodexStep.Tool
            && Inside("await tools.collaboration__wait_agent()") == CodexStep.WaitingAgent, "inside a piece of code, the first tool it calls");
        Ok(Inside("await saved()") == CodexStep.Command, "code that names no tool runs a piece stored before: a command");
    }

    private static void Projects()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var bad = new List<string>();
        foreach (var (folder, project) in new[]
        {
            (PROJECT, "demo"), (@"C:\work\demo\", "demo"), ("/srv/app", "app"), (@"C:\", ""), ("", ""), (home, ""), (home + "\\", ""),
            // a chat with no project: the last name comes from what the person wrote
            (home + @"\Documents\Codex\2026-12-22\words-of-the-person", ""), (home + @"\Documents\Codex\2026-12-22", ""),
            (@"C:\dev\Codex\plugin", "plugin"), (@"C:\dev\2026-12-22\report", "report"),
        })
            if (RolloutLine.ProjectOf(folder) != project) bad.Add($"{folder} = {RolloutLine.ProjectOf(folder)}");
        Ok(bad.Count == 0, "the project is the folder's name, and a chat with no project shows none", string.Join(", ", bad));
    }

    // ------------------------------------------------------------------ the reader

    /// <summary>A folder of this test, gone at the end.</summary>
    private sealed class Folder : IDisposable
    {
        public readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ilha-teste-codex-" + Guid.NewGuid().ToString("N")[..8]);
        public Folder() => Directory.CreateDirectory(Path);
        public string this[string name] => System.IO.Path.Combine(Path, name);

        public void Dispose()
        {
            try { Directory.Delete(Path, true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Writes like Codex does: keeps the file open, and each piece goes straight to the system.</summary>
    private sealed class Writer : IDisposable
    {
        private readonly FileStream _file;
        public Writer(string path) => _file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, bufferSize: 0);
        public void Raw(string text) => _file.Write(Encoding.UTF8.GetBytes(text));
        public void Add(params string[] lines) { foreach (string l in lines) Raw(l + "\n"); }
        public void Cut() { _file.SetLength(0); }
        public void Dispose() => _file.Dispose();
    }

    private static string Kinds(List<RolloutLine> lines) => string.Join(" ", lines.Select(l => l.Kind));

    private static void Reader()
    {
        using var folder = new Folder();
        using (var w = new Writer(folder["a.jsonl"]))
        {
            var f = new RolloutFile(folder["a.jsonl"]);
            Ok(f.Read().Count == 0, "an empty file: nothing yet");
            string meta = Meta(1);
            w.Raw(meta[..50]);
            Ok(f.Read().Count == 0, "half of the first line: nothing yet");
            w.Raw(meta[50..] + "\n");
            Ok(Kinds(f.Read()) == "Meta", "the first line, when it is whole");
            Ok(f.Read().Count == 0, "nothing new, nothing told");
            string started = Started(2, "t1");
            w.Raw(started + "\n" + started[..30]);
            Ok(Kinds(f.Read()) == "TurnStarted", "whole lines only");
            w.Raw(started[30..]);
            Ok(f.Read().Count == 0, "a line is whole when it ends");
            w.Raw("\n");
            Ok(Kinds(f.Read()) == "TurnStarted", "and then it is told once");
            w.Add(Output(3, "c1", 3_000_000), Finished(4, "t1", 2));
            var clock = Stopwatch.StartNew();
            var got = f.Read();
            Ok(got.Count == 2 && got[0] is { Kind: LineKind.Output, Call: "c1" } && got[1].Kind == LineKind.TurnFinished, "a line of 3 MB and the one after it", Kinds(got));
            w.Add(Code(5, "c2", "/*" + new string('z', 300_000) + "*/" + RUN_OUTSIDE));
            Ok(f.Read() is [{ Kind: LineKind.Call, Asks: CodexAsks.Approval }], "a call of 300 KB is read whole");
            w.Cut();
            w.Add(Meta(9), Started(10, "t2"));
            Ok(f.Read() is [{ Kind: LineKind.Meta }, { Kind: LineKind.TurnStarted, Turn: "t2" }], "a file written again from the start is read again from the start");
        }

        // opened with a lot in it already
        using (var w = new Writer(folder["b.jsonl"]))
        {
            w.Add(Meta(1, instructions: 100_000), Started(2, "t1"), Finished(3, "t1", 1), Started(4, "t2"));
            for (int i = 0; i < 30; i++) w.Add(Code(5 + i, "c" + i, RUN), Output(5.5 + i, "c" + i, 20_000));
            w.Raw(Started(50, "t3")[..40]);
            var f = new RolloutFile(folder["b.jsonl"]);
            var first = f.Read();
            Ok(first[0].Kind == LineKind.Meta && first.Exists(l => l is { Kind: LineKind.TurnStarted, Turn: "t2" }) && first.Count(l => l.Kind == LineKind.Meta) == 1,
                "600 KB already there: back to where the turn began, and the first line once", Kinds(first)[..Math.Min(200, Kinds(first).Length)]);
            w.Raw(Started(50, "t3")[40..] + "\n");
            Ok(f.Read() is [{ Turn: "t3" }], "a line that was half written then is told when it ends");
        }
        using (var w = new Writer(folder["c.jsonl"]))
        {
            w.Add(Meta(1), Started(2, "t1"));
            for (int i = 0; i < 60; i++) w.Add(Code(5 + i, "c" + i, RUN), Output(5.5 + i, "c" + i, 100_000));
            var clock = Stopwatch.StartNew();
            var first = new RolloutFile(folder["c.jsonl"]).Read();
            Ok(first[0].Kind == LineKind.Meta && first[1] is { Kind: LineKind.TurnStarted, Turn: "" } && first.Count < 100,
                $"6 MB of one turn: only the last 4 are read ({clock.ElapsedMilliseconds} ms), and it is known to be in the middle of one", first.Count);
        }
        using (var w = new Writer(folder["d.jsonl"]))
        {
            // the first line alone is longer than the first look
            w.Add(Meta(1, instructions: 400_000), Started(2, "t1"));
            var first = new RolloutFile(folder["d.jsonl"]).Read();
            Ok(Kinds(first) == "Meta TurnStarted", "a first line of 400 KB", Kinds(first));
        }
        using (var w = new Writer(folder["e.jsonl"]))
        {
            w.Raw(Meta(1, instructions: 100_000));
            var f = new RolloutFile(folder["e.jsonl"]);
            var first = f.Read();
            w.Add("", Started(2, "t1"));
            var then = f.Read();
            Ok(first is [{ Kind: LineKind.Meta }] && then[^1] is { Kind: LineKind.TurnStarted, Turn: "t1" }, "a long first line still being written", Kinds(first) + " / " + Kinds(then));
        }
    }

    // ------------------------------------------------------------------ what each thread is doing

    /// <summary>The machine with no files under it. Threads were opened at 900 and the island at 950.</summary>
    private sealed class Desk
    {
        public readonly CodexThreads M = new();
        public double Now;
        public bool Ran;
        public int Looks;
        public Desk(double since = 950) => M.Restart(since);

        public CodexNews At(double now, params string[] lines) => On(ID, now, lines);
        public CodexNews On(string id, double now, params string[] lines)
        {
            Now = now;
            var news = M.Apply(id, 900, lines.Select(Parse).OfType<RolloutLine>(), now);
            news.Add(Tick(now));
            return news;
        }
        public CodexNews Tick(double now) => M.Tick(Now = now, _ => { Looks++; return Ran; });
        public CodexThread T => M.Get(ID)!;
        /// <summary>In a turn since 1000, thinking.</summary>
        public Desk InTurn(string policy = "\"on-request\"", string reviewer = "user")
        {
            At(1000, Meta(940), Started(1000, "t1"), Context(1000.01, policy, reviewer));
            return this;
        }
    }

    private static bool Silent(CodexNews n) => n.Finished.Count + n.Waiting.Count + n.Asked.Count == 0;

    private static void Turns()
    {
        var d = new Desk();
        Ok(Silent(d.At(960, Meta(940))) && d.M.Working().Count == 0 && d.M.NextDeadline() == null, "a thread that is open and quiet: nothing on the pill, no clock");
        d.InTurn();
        Ok(d.T is { InTurn: true, Since: 1000, Step: CodexStep.Thinking, Project: "demo" } && d.M.NextDeadline() == null, "a message was sent: thinking, since when, in which project");
        d.At(1010, Code(1010, "c1", RUN));
        Ok(d.T.Step == CodexStep.Command && d.M.NextDeadline() == null, "a command is running");
        d.At(1012, Output(1012, "c1"));
        Ok(d.T.Step == CodexStep.Command && d.M.NextDeadline() == 1015, "it ended: it stays for a moment, so quick ones can be read");
        d.Tick(1014.9);
        var kept = d.T.Step;
        d.Tick(1015);
        Ok(kept == CodexStep.Command && d.T.Step == CodexStep.Thinking && d.M.NextDeadline() == null, "and then it is thinking again");
        d.At(1016, Code(1016, "a", RUN), Function(1016, "b", "wait_agent", space: "collaboration"));
        var both = d.T.Step;
        d.At(1017, Output(1017, "b"));
        Ok(both == CodexStep.WaitingAgent && d.T.Step == CodexStep.Command, "two at once: the newest shows, and then the one still going on", $"{both}, {d.T.Step}");
        d.At(1018, Output(1018, "a"), Line(1018, "response_item", "\"type\":\"web_search_call\""));
        Ok(d.T.Step == CodexStep.Searching, "what is written only when it is over shows for a moment too");
        d.At(1019, Function(1019, "p", "update_plan"));
        Ok(d.T.Step == CodexStep.Thinking, "the plan is no step");

        var n = d.At(1060, Output(1059, "p"), Finished(1060, "t1", 60));
        Ok(Silent(n) && d.M.Working().Count == 1 && d.M.NextDeadline() == 1060 + CodexThreads.AFTER_END, "the turn ended: a moment to see if another one begins right behind");
        n = d.Tick(1061.2);
        Ok(n.Finished is [{ Seconds: 60, Project: "demo", Failed: false, Asked: false }] && d.M.Working().Count == 0 && d.M.NextDeadline() == null, "none did: finished, told once, with the time it took", n.Finished.FirstOrDefault());
        Ok(Silent(d.At(1070, Message(1070), Line(1070, "event_msg", "\"type\":\"thread_settings_applied\""), Code(1071, "z", RUN), Output(1071, "z"))) && d.M.Working().Count == 0, "what comes after the end does not mean it is working");

        d = new Desk().InTurn();
        d.At(1060, Finished(1060, "t1", 60));
        n = d.At(1060.8, Started(1060.8, "t2"));
        n.Add(d.Tick(1070));
        Ok(Silent(n) && d.T is { InTurn: true, Since: 1060.8 }, "another turn right behind (a message in the queue): it did not stop, so no alert");

        d = new Desk().InTurn();
        Ok(Silent(d.At(1060, Aborted(1060, "t1"))) && d.M.Working().Count == 0 && Silent(d.Tick(1070)), "interrupted by the person: it goes away with no alert");
        d = new Desk().InTurn();
        d.At(1060, Finished(1060, "t1", 60, error: true));
        Ok(d.Tick(1062).Finished is [{ Failed: true }], "an error is told as one");
        d = new Desk().InTurn();
        d.At(1001, Finished(1001, "t1", 1));
        Ok(d.M.Working().Count == 0 && Silent(d.Tick(1010)), "a turn of a second was a command of the terminal: no alert");
        d = new Desk().InTurn();
        d.At(1060, Finished(1060, "another", 60));
        Ok(d.T.InTurn && d.M.NextDeadline() == null, "the end of another turn is not the end of this one");
        d.At(1300, Finished(1061, "t1", 61));
        Ok(d.M.Working().Count == 0 && Silent(d.Tick(1310)), "an end from four minutes ago (the PC slept) is not news");

        // the island opens in the middle of everything
        d = new Desk(since: 2000);
        n = d.At(2000, Meta(940), Started(1000, "t1"), Finished(1050, "t1", 50), Started(1900, "t2"), Function(1910, "q", "request_user_input"));
        Ok(Silent(n) && d.T is { InTurn: true, Since: 1900, NeedsPerson: true }, "the island opened later: the state is built and the past alerts nobody");
        n = d.At(2100, Output(2100, "q"), Finished(2100, "t2", 200));
        n.Add(d.Tick(2102));
        Ok(n.Finished.Count == 1, "and what happens from then on does");

        d = new Desk();
        d.At(5000, Meta(940), Started(800, "t1"));
        Ok(d.M.Working().Count == 0, "a turn older than the program that has the thread open was cut off with the one before");
        d = new Desk();
        d.At(1000, Meta(940), Meta(200, "019b0000-0000-7000-8000-000000000000", @"C:\work\other"), Started(1000, "old", really: 300), Finished(1000, "old", 60).Replace("\"completed_at\":1000", "\"completed_at\":360"));
        n = d.Tick(1010);
        Ok(d.T is { InTurn: false, Project: "demo" } && Silent(n), "a fork begins with the other thread's lines: its turns are not running here, nor is its project this one's");

        d = new Desk();
        d.At(1000, new[] { Meta(940) });
        d.M.Apply(ID, 900, new[] { new RolloutLine { Kind = LineKind.TurnStarted, At = 990 }, Parse(Code(1000, "c", RUN))! }, 1000);
        Ok(d.T is { InTurn: true, Since: 0, Step: CodexStep.Command } && CodexText.Since(d.T) == "Working", "in the middle of a very long turn: working, with no hour made up");
        d.At(1060, Finished(1060, "t1", 4000));
        Ok(d.Tick(1062).Finished is [{ Seconds: 4000 }], "and its end is still told, with its real time");

        d = new Desk().InTurn();
        Ok(Silent(d.M.Close(ID)) && d.M.Get(ID) == null && d.M.Working().Count == 0, "the window was closed in the middle of a turn: gone, with no alert");
        d = new Desk().InTurn();
        d.At(1060, Finished(1060, "t1", 60));
        Ok(d.M.Close(ID).Finished.Count == 1, "closed right after the end: the end is told at once");
        d.InTurn();
        d.M.Restart(3000);
        Ok(d.M.Get(ID) == null, "a new folder forgets the threads of the old one");
    }

    private static void Person()
    {
        var d = new Desk().InTurn();
        var n = d.At(1010, Function(1010, "q", "request_user_input"));
        Ok(n.Waiting is [{ Waiting: CodexAsks.Answer, WaitingSince: 1010 }] && d.T.NeedsPerson, "a question stops the turn: told at once");
        Ok(Silent(d.Tick(1020)) && Silent(d.At(1021, Message(1021))), "and only once");
        d.At(1030, Output(1030, "q", kind: "function_call_output"));
        Ok(d.T is { NeedsPerson: false, InTurn: true }, "answered: it goes on");
        n = d.At(1040, Function(1040, "q2", "request_user_input"));
        Ok(n.Waiting.Count == 1, "another question is told again");
        n = d.At(1050, Output(1050, "q2"), Function(1050, "q3", "request_user_input"));
        Ok(n.Waiting is [{ WaitingSince: 1050 }], "also when it comes in the same breath as the answer to the last one");
        Ok(Silent(d.At(1055, Aborted(1055, "t1"))) && !d.T.NeedsPerson, "interrupted while it waited: nothing is waiting any more");

        d = new Desk().InTurn();
        n = d.At(1010, Function(1010, "q", "request_user_input_async"), Output(1010.1, "q"));
        Ok(Silent(n) && !d.T.NeedsPerson && d.M.NextDeadline() is > 1010 and <= 1014, "a question left on the screen does not stop it");
        n = d.Tick(1014);
        Ok(n.Asked.Count == 1 && Silent(d.Tick(1030)), "it is told a moment later, once");
        d = new Desk().InTurn();
        d.At(1010, Function(1010, "q", "request_user_input_async"), Output(1010.1, "q"), Finished(1011, "t1", 11));
        n = d.Tick(1020);
        Ok(n.Finished is [{ Asked: true }] && n.Asked.Count == 0, "when it is the last thing of the turn, the end tells it: one alert");

        d = new Desk().InTurn();
        Ok(d.At(1010, Function(1010, "p", "request_permissions")).Waiting is [{ Waiting: CodexAsks.Permission }], "a permission request stops the turn");
        d = new Desk().InTurn(reviewer: "auto_review");
        Ok(Silent(d.At(1010, Function(1010, "p", "request_permissions"))) && !d.T.NeedsPerson, "unless Codex's own reviewer answers it");
    }

    private static void Approvals()
    {
        var d = new Desk().InTurn();
        var n = d.At(1010, Code(1010, "c", RUN_OUTSIDE));
        Ok(Silent(n) && d.Looks == 0 && d.M.NextDeadline() == 1014, "a command that may need an approval: a look in 4 seconds");
        n = d.Tick(1014);
        Ok(d.Looks == 1 && n.Waiting is [{ Waiting: CodexAsks.Approval }] && d.M.NextDeadline() == 1017, "nothing started: it is waiting for a yes", $"{d.Looks}, {d.M.NextDeadline()}");
        Ok(Silent(d.Tick(1017)) && d.Looks == 2, "still nothing: told already");
        d.Ran = true;
        d.Tick(1020);
        Ok(d.T is { NeedsPerson: false, Step: CodexStep.Command } && d.Looks == 3 && d.M.NextDeadline() == null, "it started: allowed, and there is nothing to look at any more");

        d = new Desk().InTurn();
        d.At(1010, Code(1010, "c", RUN_OUTSIDE));
        d.Tick(1014);
        for (double t = 1014; t < 4600; t++) d.Tick(t);
        Ok(d.Looks is > 100 and < 160 && d.T.NeedsPerson, "an hour of waiting: the looks get further apart, up to every 30 seconds", d.Looks);

        d = new Desk { Ran = true }.InTurn();
        d.At(1010, Code(1010, "c", RUN_OUTSIDE));
        Ok(Silent(d.Tick(1014)) && Silent(d.Tick(1100)) && d.Looks == 1, "a command that started never becomes a request, however long it takes");
        d = new Desk().InTurn();
        d.At(1010, Code(1010, "c", RUN_OUTSIDE), Output(1012, "c"));
        Ok(Silent(d.Tick(1014)) && d.Looks == 0, "over before the first look");
        foreach (var (policy, reviewer, command, looks, what) in new[]
        {
            ("\"on-request\"", "auto_review", RUN_OUTSIDE, 0, "Codex's own reviewer answers: never told"),
            ("\"never\"", "user", RUN_OUTSIDE, 0, "a policy that never asks: never told"),
            ("\"on-request\"", "user", RUN, 0, "an ordinary command inside the sandbox: never told"),
            ("\"untrusted\"", "user", RUN, 1, "a policy that trusts nothing: any command may be waiting"),
            ("{\"granular\":{}}", "user", RUN_OUTSIDE, 1, "a detailed policy"),
            ("\"on-request\"", "", RUN_OUTSIDE, 1, "an older version, that does not say who answers"),
        })
        {
            d = new Desk().InTurn(policy, reviewer);
            d.At(1010, Code(1010, "c", command));
            d.Tick(1014);
            Ok(d.Looks == looks && d.T.NeedsPerson == looks > 0, what, $"{d.Looks} looks");
        }
    }

    private static void Several()
    {
        const string A = "019b44d2-0000-7000-8000-00000000000a", B = "019b44d2-0000-7000-8000-00000000000b", C = "019b44d2-0000-7000-8000-00000000000c";
        var d = new Desk();
        d.On(A, 1000, Meta(940, A, @"C:\work\first"), Started(1000, "a"));
        d.On(B, 1010, Meta(940, B, @"C:\work\second"), Started(1010, "b"));
        d.On(C, 1020, Meta(940, C, @"C:\work\third"), Started(1020, "c"));
        string Order() => string.Join(" ", d.M.Working().Select(t => t.Project));
        Ok(Order() == "third second first", "the one that began last comes first", Order());
        d.On(A, 1030, Code(1030, "x", RUN));
        Ok(Order() == "third second first", "and what they do along the way does not shuffle them");
        d.On(A, 1040, Output(1040, "x"), Function(1040, "q", "request_user_input"));
        Ok(Order() == "first third second", "the one that needs the person goes in front", Order());

        var activity = new CodexActivity(d.M);
        activity.Refresh();
        Ok(activity.Ativa, "the pill is there while somebody works");
        d.On(A, 1050, Output(1050, "q"), Finished(1050, "a", 50));
        d.On(B, 1050, Aborted(1050, "b"));
        d.On(C, 1050, Finished(1050, "c", 30));
        var n = d.Tick(1052);
        activity.Refresh();
        Ok(n.Finished.Select(e => e.Project).Order().SequenceEqual(new[] { "first", "third" }) && !activity.Ativa, "each one ends with its own alert, and the pill goes with the last", string.Join(" ", n.Finished.Select(e => e.Project)));
    }

    private static void Programs()
    {
        // pid, parent, name; and when each one began
        var all = new List<(uint Pid, uint Parent, string Exe)> { (0, 0, "[System Process]"), (4, 0, "System"), (10, 4, "explorer.exe"), (20, 10, "codex.exe"), (21, 20, "codex.exe"), (30, 10, "game.exe") };
        var began = new Dictionary<uint, double?> { [10] = 1, [20] = 100, [21] = 100, [30] = 5000 };
        var asked = new List<uint>();
        double? When(uint pid) { asked.Add(pid); return began[pid]; }
        Ok(!CodexPrograms.StartedSince(all, When, 1000), "Codex is open and started nothing");
        Ok(!asked.Contains(30) && !asked.Contains(10), "no other program is touched, a game least of all", string.Join(",", asked));
        all.Add((40, 21, "powershell.exe"));
        all.Add((41, 40, "node.exe"));
        began[40] = 200;
        began[41] = 1500;
        Ok(CodexPrograms.StartedSince(all, When, 1000), "a program started by one that Codex started");
        Ok(!CodexPrograms.StartedSince(all, When, 1600), "one from before the command says nothing about it");
        began[41] = null;
        Ok(CodexPrograms.StartedSince(all, When, 1600), "one that cannot be asked may be the command: no false alarm");
        Ok(CodexPrograms.StartedSince(new List<(uint, uint, string)> { (4, 0, "System") }, When, 1), "Codex not in the list (it runs somewhere else): no way to tell, so nothing is said");
        using var me = Process.GetCurrentProcess();
        double mine = (me.StartTime.ToUniversalTime() - DateTime.UnixEpoch).TotalSeconds;
        Ok(CodexPrograms.CreatedAt((uint)me.Id) is { } at && Math.Abs(at - mine) < 0.01, "when a program began, from Windows");
        CodexPrograms.StartedSince(0);
    }

    // ------------------------------------------------------------------ files

    /// <summary>A Codex folder that behaves like the real one: a lock held for each open thread, and rollouts that stay open and grow.</summary>
    private sealed class FakeCodex : IDisposable
    {
        private readonly Folder _folder = new();
        public string Home => _folder[".codex"];
        public string Locks => Path.Combine(Home, "thread-writer-locks");
        public string Sessions => Path.Combine(Home, "sessions");
        public void Install() { Directory.CreateDirectory(Locks); Directory.CreateDirectory(Sessions); }
        public void Dispose() => _folder.Dispose();
    }

    private sealed class FakeThread : IDisposable
    {
        public readonly string Id, Rollout, LockPath;
        private FileStream? _lock;
        private Writer? _file;

        public FakeThread(FakeCodex codex, DateTimeOffset? made = null, string? id = null)
        {
            var when = made ?? DateTimeOffset.UtcNow;
            Id = id ?? Guid.CreateVersion7(when).ToString();
            var day = when.ToLocalTime();
            Rollout = Path.Combine(codex.Sessions, day.ToString("yyyy"), day.ToString("MM"), day.ToString("dd"), $"rollout-{day:yyyy-MM-dd'T'HH-mm-ss}-{Id}.jsonl");
            LockPath = Path.Combine(codex.Locks, Id + ".lock");
        }

        /// <param name="ago">How long ago it was opened, in seconds.</param>
        public FakeThread Open(double ago = 0)
        {
            _lock = new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
            if (ago > 0) File.SetLastWriteTimeUtc(LockPath, DateTime.UtcNow.AddSeconds(-ago));
            _lock.Lock(0, long.MaxValue);
            return this;
        }

        public void Write(params string[] lines)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Rollout)!);
            _file ??= new Writer(Rollout);
            _file.Add(lines);
        }

        /// <param name="crash">The program died: Windows lets go of the lock and its file stays.</param>
        public void Close(bool crash = false)
        {
            _file?.Dispose();
            _file = null;
            if (!crash && _lock != null) File.Delete(LockPath);
            _lock?.Dispose();
            _lock = null;
        }

        public void Dispose() => Close();
    }

    private static bool Until(Func<bool> done, int ms = 15000)
    {
        long end = Environment.TickCount64 + ms;
        while (!done())
        {
            if (Environment.TickCount64 > end) return false;
            // the module's half of the tests runs on this thread, like it does on the interface's
            System.Windows.Forms.Application.DoEvents();
            Thread.Sleep(5);
        }
        return true;
    }

    private static double Clock() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    private static void Watcher()
    {
        using var codex = new FakeCodex();
        var told = new List<(string Id, RolloutLine Line)>();
        var closed = new List<string>();
        bool Told(string id, Func<RolloutLine, bool> which) { lock (told) return told.Exists(x => x.Id == id && which(x.Line)); }
        bool Closed(string id) { lock (told) return closed.Contains(id); }
        using (var w = new CodexWatcher(codex.Home, (id, _, lines) => { lock (told) told.AddRange(lines.Select(l => (id, l))); }, id => { lock (told) closed.Add(id); }, name: "teste"))
        {
            Thread.Sleep(250);
            Ok(w.Counts == (0, 0, 0) && told.Count == 0, "no Codex on the PC: asleep");
            codex.Install();
            using var a = new FakeThread(codex).Open();
            Ok(Until(() => w.Counts.Open == 1) && w.Counts.Followed == 0, "installed later, and a thread opened: known, with nothing said in it yet", w.Counts);
            double t = Clock();
            a.Write(Meta(t, a.Id));
            Ok(Until(() => Told(a.Id, l => l.Kind == LineKind.Meta)), "its first message: the rollout appears and is followed", w.Counts);
            Thread.Sleep(150);
            Ok(w.Counts == (1, 1, 0), "this disk tells of every write", w.Counts);

            // the writer keeps the file open, which is what a FileSystemWatcher does not see
            var worst = 0L;
            bool every = true;
            for (int i = 0; i < 5; i++)
            {
                string call = "c" + i;
                var clock = Stopwatch.StartNew();
                a.Write(Code(Clock(), call, RUN));
                every &= Until(() => Told(a.Id, l => l.Call == call), 5000);
                worst = Math.Max(worst, clock.ElapsedMilliseconds);
                Thread.Sleep(30);
            }
            Ok(every, $"five lines in a file that stays open: each one told (the slowest in {worst} ms)");
            var write = Stopwatch.StartNew();
            for (int i = 0; i < 200; i++) a.Write(Output(Clock(), "c0"));
            write.Stop();
            a.Write(Output(Clock(), "big", 3_000_000), Code(Clock(), "after", RUN));
            Ok(Until(() => Told(a.Id, l => l is { Kind: LineKind.Output, Call: "big" }) && Told(a.Id, l => l.Call == "after")), "200 lines in a burst, one of 3 MB and the next");
            lock (told) Ok(told.Count(x => x.Line is { Kind: LineKind.Output, Call: "c0" }) == 200, "none lost and none twice", told.Count(x => x.Line.Call == "c0"));
            Ok(write.ElapsedMilliseconds < 2000, $"and the writer is not held back (200 writes in {write.ElapsedMilliseconds} ms)");

            using var exec = new FakeThread(codex).Open();
            exec.Write(Meta(t, exec.Id, source: "\"exec\""), Started(t, "t1"));
            Ok(Until(() => w.Counts is { Open: 2, Followed: 1 }) && !Told(exec.Id, _ => true), "a program running Codex by itself is let go after its first line", w.Counts);

            // closed: the last lines come before the news that it closed
            a.Write(Finished(Clock(), "last", 9));
            a.Close();
            Ok(Until(() => Closed(a.Id)) && Told(a.Id, l => l is { Kind: LineKind.TurnFinished, Turn: "last" }), "closed: its last lines, and then that it closed");
            exec.Close();

            // a program that dies tells nobody
            using var dead = new FakeThread(codex).Open();
            dead.Write(Meta(t, dead.Id), Started(t, "t1"));
            Until(() => Told(dead.Id, l => l.Kind == LineKind.TurnStarted));
            dead.Close(crash: true);
            Thread.Sleep(300);
            bool before = Closed(dead.Id);
            w.Check();
            Ok(!before && File.Exists(dead.LockPath) && Until(() => Closed(dead.Id)), "a crash leaves the lock file behind: the check finds out", $"{before}");

            // a thread of another week, packed by Codex and unpacked when somebody goes on with it
            using var old = new FakeThread(codex, DateTimeOffset.UtcNow.AddDays(-40));
            Directory.CreateDirectory(Path.GetDirectoryName(old.Rollout)!);
            File.WriteAllText(old.Rollout + ".zst", "packed");
            old.Open();
            Until(() => w.Counts.Open == 1);
            Thread.Sleep(200);
            bool quiet = w.Counts.Followed == 0;
            old.Write(Meta(t - 40 * 86400, old.Id), Started(t, "again"));
            Ok(quiet && Until(() => Told(old.Id, l => l.Turn == "again")), "an old thread, packed until somebody goes on with it", w.Counts);
            old.Close();
            Until(() => Closed(old.Id));
            old.Open();
            lock (told) told.Clear();
            Ok(Until(() => Told(old.Id, l => l.Turn == "again")), "opened again: found by the date in its id, and read again");

            // read as a time, the beginning of this one is the year 10889
            using var odd = new FakeThread(codex, DateTimeOffset.UtcNow.AddDays(-300), "ffffffff-ffff-4fff-bfff-ffffffffffff");
            odd.Write(Meta(t, odd.Id), Started(Clock(), "odd"));
            odd.Open();
            Ok(Until(() => Told(odd.Id, l => l.Turn == "odd")), "an older kind of id, with no date in it: looked for everywhere, and found", w.Counts);
            odd.Close();
            Until(() => Closed(odd.Id));

            // a lock that is made and taken only a moment later
            string slow = Guid.CreateVersion7().ToString(), slowPath = Path.Combine(codex.Locks, slow + ".lock");
            using (var file = new FileStream(slowPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            {
                Thread.Sleep(400);
                int first = w.Counts.Open;
                file.Lock(0, long.MaxValue);
                Ok(first == 1 && Until(() => w.Counts.Open == 2, 5000), "a lock taken late is still found", $"{first}, {w.Counts}");
            }
            File.WriteAllText(Path.Combine(codex.Locks, ".coordination.lock"), "");
            old.Write(Started(Clock(), "end"));
            Until(() => Told(old.Id, l => l.Turn == "end"));
            using (var free = new FileStream(old.Rollout, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) { }
            w.Dispose();
            lock (told) told.Clear();
            old.Write(Started(Clock(), "nobody"));
            Thread.Sleep(200);
            lock (told) Ok(told.Count == 0, "stopped: silent");
            old.Close();
            bool alone = true;
            try { using var only = new FileStream(old.Rollout, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) { alone = false; }
            Ok(alone, "and nothing of Codex's is kept open");
        }
        Ok(FileLock.IsHeld(Path.Combine(codex.Locks, "not-there.lock")) == false, "a lock that is not there is not held");
        var born = new DateTimeOffset(2026, 8, 3, 1, 2, 3, 456, TimeSpan.Zero);
        Ok(CodexWatcher.Began(Guid.CreateVersion7(born).ToString()) == born.UtcDateTime, "the time a thread began is in its id", CodexWatcher.Began(Guid.CreateVersion7(born).ToString()));
        Ok(new[] { "ffffffff-ffff-4fff-bfff-ffffffffffff", "ffffffff-ffff-7fff-bfff-ffffffffffff", "00000000-0001-7000-8000-000000000000", Guid.CreateVersion7(DateTimeOffset.UtcNow.AddDays(3)).ToString() }
            .All(id => CodexWatcher.Began(id) == null), "and an id with no time, or with one that cannot be, says nothing");
        Ok(CodexWatcher.HomeOf(@"  %TEMP%\x ") == Path.Combine(Environment.ExpandEnvironmentVariables("%TEMP%"), "x"), "the folder in the settings wins", CodexWatcher.HomeOf(@"  %TEMP%\x "));
        string? variable = Environment.GetEnvironmentVariable("CODEX_HOME");
        try
        {
            Environment.SetEnvironmentVariable("CODEX_HOME", @"D:\codex-home");
            Ok(CodexWatcher.HomeOf("") == @"D:\codex-home", "then CODEX_HOME, like in Codex");
            Environment.SetEnvironmentVariable("CODEX_HOME", null);
            Ok(CodexWatcher.HomeOf("").EndsWith(@"\.codex"), "then the user's .codex");
        }
        finally { Environment.SetEnvironmentVariable("CODEX_HOME", variable); }
    }

    /// <summary>From the files to the alerts, with everything but the island itself.</summary>
    private static void Module()
    {
        var info = CatalogoDeModulos.Descobrir().Find(m => m.Info.Id == "codex").Info;
        Ok(info is { LigadoPorPadrao: true } && info.Name == "Codex", "a module of its own, on by default");
        var defaults = new JsonObject { ["ligado"] = true }.Deserialize<ConfigCodex>(Config.Json)!;
        Ok(defaults is { Folder: "", AlertWhenFinished: true }, "a section with only the switch has the defaults");

        using var codex = new FakeCodex();
        codex.Install();
        using var a = new FakeThread(codex).Open(ago: 600);
        double t = Clock();
        // it was already at work when the island opened
        a.Write(Meta(t - 500, a.Id), Started(t - 400, "t0"), Finished(t - 300, "t0", 100), Started(t - 60, "t1"), Context(t - 60));
        var shown = new List<Alerta>();
        var gone = new List<Alerta>();
        var m = new CodexModule();
        JsonObject Settings(string folder, bool finished) => new() { ["pastaCodex"] = folder, ["alertarAoTerminar"] = finished };
        try
        {
            m.Begin(new ConfigCodex { Folder = codex.Home }, Programa.NaInterface, shown.Add, gone.Add);
            string Pill() => m.Activity.Now is { } l ? $"{l.Project}: {l.Status}" : "";
            Ok(Until(() => Pill() == "demo: Thinking") && m.Activity.Ativa && shown.Count == 0, "the island opens in the middle of a turn: it is on the pill, and the past alerts nobody", $"{Pill()}, {shown.Count}");
            a.Write(Code(Clock(), "c1", RUN));
            Ok(Until(() => Pill() == "demo: Running a command"), "a command reaches the pill", Pill());
            a.Write(Output(Clock(), "c1"), Function(Clock(), "q", "request_user_input"));
            Ok(Until(() => shown.Count == 1) && shown[0] is { Tipo: "codex", Som: "alerta" } && shown[0].Dono == m.Activity && Pill() == "demo: Asked a question", "a question: an alert, and the pill says it", Pill());
            Ok(shown[0] is { Importante: false, PermitidoNoCompetitivo: false }, "with no way around competitive games and Do Not Disturb");
            Ok(gone.Count == 0, "the alert stays while the question does");
            a.Write(Output(Clock(), "q", kind: "function_call_output"));
            Ok(Until(() => gone.Count == 1) && gone[0] == shown[0] && Until(() => Pill() == "demo: Thinking"), "answered in Codex: the alert is taken away", Pill());
            a.Write(Finished(Clock(), "t1", 60));
            Ok(Until(() => shown.Count == 2) && shown[1] is { Tipo: "codex", Som: "claude" } && !m.Activity.Ativa, "finished: one alert, and the pill is gone", shown.Count);

            m.ConfigMudou(Settings(codex.Home, finished: false));
            a.Write(Started(Clock() - 30, "t2"));
            Until(() => m.Activity.Ativa);
            a.Write(Finished(Clock(), "t2", 30));
            Ok(Until(() => !m.Activity.Ativa) && shown.Count == 2, "with that alert turned off, the end is quiet", shown.Count);
            a.Write(Started(Clock() - 30, "t3"), Function(Clock(), "q2", "request_user_input"));
            Ok(Until(() => shown.Count == 3) && gone.Count == 1, "but a question still alerts");

            m.ConfigMudou(Settings(codex.Home + "-another", finished: true));
            Ok(!m.Activity.Ativa && gone.Count == 2, "another folder in the settings: what was on the pill goes, with its alert");
            m.ConfigMudou(Settings(codex.Home, finished: true));
            Ok(Until(() => Pill() == "demo: Asked a question") && shown.Count == 3, "and back: the state is there again, with nothing told twice", $"{Pill()}, {shown.Count}");
            m.ConfigMudou(Settings("??<>|", finished: true));
            Ok(!m.Activity.Ativa, "a folder that cannot exist does no harm");
            m.ConfigMudou(Settings(codex.Home, finished: true));
            Until(() => m.Activity.Ativa);
        }
        finally { m.Parar(); }
        int count = shown.Count;
        a.Write(Finished(Clock(), "t3", 30));
        long end = Environment.TickCount64 + 1700;
        Until(() => Environment.TickCount64 > end);
        Ok(shown.Count == count, "turned off: silent");
    }

    private static void Words()
    {
        var bad = new List<string>();
        foreach (string language in new[] { "pt", "en" })
        {
            Lang.Set(language);
            var steps = Enum.GetValues<CodexStep>().Select(CodexText.Step).ToList();
            if (steps.Distinct().Count() != steps.Count) bad.Add(language + ": two steps with one text");
            var t = new CodexThread { Id = ID, Project = "demo", InTurn = true, Waiting = CodexAsks.Approval, WaitingSince = 1000, Since = 900 };
            var ended = new CodexNews.Ending(ID, "demo", 125, false, false);
            bad.AddRange(new[] { CodexText.Status(t), CodexText.Since(t), CodexText.Asks(t).Title, CodexText.Asks(t).Sub, CodexText.Ended(ended).Title }.Concat(steps)
                .Where(s => s.Length == 0 || s.Contains('—')).Select(s => $"{language}: '{s}'"));
        }
        Ok(bad.Count == 0, "every step has a text of its own, in both languages", string.Join(", ", bad));
        Lang.Set("pt");
        var none = new CodexThread { Id = ID, InTurn = true, Waiting = CodexAsks.Answer };
        Ok(CodexText.Ended(new CodexNews.Ending(ID, "demo", 125, false, false)) == ("Codex terminou", "demo · 2 min 5 s") && CodexText.Ended(new CodexNews.Ending(ID, "", 0, true, false)) == ("Codex parou com erro", "Codex")
            && CodexText.Ended(new CodexNews.Ending(ID, "demo", 3, false, true)).Title == "Codex fez uma pergunta" && CodexText.Asks(none) == ("Codex fez uma pergunta", "Responda no Codex"), "the alerts, in Portuguese");
        Lang.Set("en");
        Ok(CodexText.Ended(new CodexNews.Ending(ID, "demo", 125, false, false)) == ("Codex finished", "demo · 2 min 5 s") && CodexText.Asks(new CodexThread { Id = ID, Project = "demo", InTurn = true, Waiting = CodexAsks.Permission }) == ("Codex asks for permission", "demo · answer in Codex"), "the alerts, in English");
    }

    // ------------------------------------------------------------------ look

    /// <summary>The scenes of the island, drawn by their own code into a picture: nothing opens on the screen.</summary>
    private static void Look()
    {
        const string LONG = @"C:\work\a-project-with-a-very-long-name-that-does-not-fit";
        using var g = new Grafico();
        var p = new Palco(g);
        double now = Clock();
        // a scene reads its activity when it is drawn, so each state has threads of its own
        CodexActivity With(params (string Folder, string Doing)[] threads)
        {
            var m = new CodexThreads();
            m.Restart(now - 1000);
            for (int i = 0; i < threads.Length; i++)
            {
                double began = now - 100 * (i + 1);
                string id = $"019b44d2-0000-7000-8000-00000000000{i}";
                m.Apply(id, now - 900, new[] { Meta(now - 900, id, threads[i].Folder), Started(began, "t"), Context(began, folder: threads[i].Folder), threads[i].Doing }.Select(Parse).OfType<RolloutLine>(), now);
            }
            var activity = new CodexActivity(m);
            activity.Refresh();
            return activity;
        }
        string running = Code(now, "c", RUN), editing = Code(now, "c", "await tools.apply_patch(p)"), waiting = Function(now, "c", "write_stdin"), asking = Function(now, "c", "request_user_input"), thinking = Message(now);
        foreach (string language in new[] { "pt", "en" })
        {
            Lang.Set(language);
            CodexActivity one = With((PROJECT, running)), quiet = With(("", thinking)), wide = With((LONG, waiting)), three = With((PROJECT, thinking), (LONG, editing), ("", running)), asks = With((PROJECT, asking), (LONG, waiting));
            var scenes = new List<Cena>
            {
                one.Criar(p, Forma.Bolha), one.Criar(p, Forma.Compacta), one.Criar(p, Forma.Expandida),
                quiet.Criar(p, Forma.Compacta), quiet.Criar(p, Forma.Expandida), wide.Criar(p, Forma.Compacta),
                three.Criar(p, Forma.Expandida), asks.Criar(p, Forma.Bolha), asks.Criar(p, Forma.Compacta), asks.Criar(p, Forma.Expandida),
                CodexModule.NewAlert(one, CodexText.Ended(new CodexNews.Ending(ID, "demo", 125, false, false)), CodexMark.Mood.Done, "").Criar(p),
                CodexModule.NewAlert(one, CodexText.Asks(new CodexThread { Id = ID, Project = "demo", InTurn = true, Waiting = CodexAsks.Permission }), CodexMark.Mood.Waiting, "").Criar(p),
            };
            string png = Path.Combine(Path.GetTempPath(), $"ilha-codex-{language}.png");
            File.Delete(png);
            Offscreen.Scenes(png, p, scenes);
            Ok(File.Exists(png), "pill, card and alerts drawn in " + png);
            var others = scenes[6].Botoes;
            string before = three.Now?.Project ?? "";
            others[0].Acao();
            Ok(others.Count == 2 && before == "demo" && three.Now is { Project: not "demo" } l && l.Status == CodexText.Step(CodexStep.Editing), "the card with three threads: a click on another one shows it", $"{others.Count}, {before}, {three.Now}");
            foreach (var s in scenes) s.Soltar();
        }
    }

    // ------------------------------------------------------------------ the real one, read only

    private static void RealFolder()
    {
        string home = CodexWatcher.HomeOf(""), sessions = Path.Combine(home, "sessions");
        if (!Directory.Exists(sessions)) { Ok(true, "no Codex on this PC"); return; }
        var files = Directory.EnumerateFiles(sessions, "rollout-*.jsonl", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).Take(40).ToList();
        int lines = 0, calls = 0, turns = 0, whole = 0;
        long bytes = 0, slowest = 0;
        var steps = new HashSet<CodexStep>();
        foreach (string path in files)
        {
            var clock = Stopwatch.StartNew();
            var read = new RolloutFile(path).Read();
            slowest = Math.Max(slowest, clock.ElapsedMilliseconds);
            bytes += new FileInfo(path).Length;
            lines += read.Count;
            calls += read.Count(l => l.Kind == LineKind.Call);
            turns += read.Count(l => l.Kind == LineKind.TurnStarted);
            steps.UnionWith(read.Where(l => l.Kind == LineKind.Call).Select(l => l.Step));
            if (read.Count > 0 && read[0].Kind == LineKind.Meta && path.Contains(read[0].Thread, StringComparison.OrdinalIgnoreCase)) whole++;
        }
        Ok(whole == files.Count, $"{files.Count} real rollouts ({bytes / 1048576.0:0.0} MB): {whole} with their own first line, {lines} lines read, {turns} turns, {calls} calls, {steps.Count} kinds of step, the slowest in {slowest} ms");
        int personal = 0;
        using (var w = new CodexWatcher(home, (_, _, read) => { if (read[0].Kind == LineKind.Meta) Interlocked.Increment(ref personal); }, _ => { }, name: "teste"))
        {
            Until(() => w.Counts.Open > 0, 1000);
            Until(() => false, 500);
            var (open, followed, slow) = w.Counts;
            Ok(slow == 0, $"now: {open} threads open, {followed} followed, {personal} somebody talks to", slow);
        }
    }
}
