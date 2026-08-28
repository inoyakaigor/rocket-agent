using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The real <see cref="IAgentRunner"/>: the <c>[agent]</c> command of SPEC §3 started as an
/// external process, the prompt on its stdin and the answer read off its stdout.
///
/// This is the half of SPEC §10 that no test covers, and deliberately so — queueing, statuses
/// and which step may run at all are decidable without a process, and a test that had to start
/// <c>claude -p</c> to check them would be checking the machine. What is left here is therefore
/// kept as thin as it can be: assemble a prompt, run one command, read one answer.
/// </summary>
public sealed class ProcessAgentRunner : IAgentRunner
{
    /// <summary>How much of a command's own output is quoted back in an error.</summary>
    private const int ErrorTextLimit = 500;

    private readonly ILogSink _log;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// The timeout is the runner's and not the command's, because a command that never exits
    /// would otherwise hold the run at <c>running</c> forever, and SPEC §10 has no status for
    /// "still going since yesterday" — a stuck step has to become a <c>failed</c> row with a
    /// reason in it.
    /// </summary>
    public ProcessAgentRunner(ILogSink log, TimeSpan? timeout = null)
    {
        _log = log;
        _timeout = timeout ?? TimeSpan.FromMinutes(30);
    }

    /// <summary>
    /// Step 1 over a whole room's batch (SPEC §10) — the same command, the same JSON answer and
    /// the same refusal to guess at a malformed one as <see cref="ClassifyAsync"/>. Only the
    /// prompt differs, and only in what is being classified: a period of one room instead of a
    /// single message. Step 2 has no counterpart here, because SPEC §10 never starts the
    /// executor for a summary.
    /// </summary>
    public async Task<ClassifierVerdict> ClassifyDigestAsync(
        DigestRequest request,
        CancellationToken cancellationToken = default) =>
        Verdict(await RunAsync(request.Command, DigestPrompt(request), cancellationToken));

    /// <summary>
    /// Step 1 of SPEC §10. The expected answer is the JSON <c>{ "category", "reason" }</c>;
    /// anything else is a failure of the step rather than a guess at what was meant — a run
    /// recorded under a category nobody named is worse than one recorded as failed.
    /// </summary>
    public async Task<ClassifierVerdict> ClassifyAsync(
        ClassifierRequest request,
        CancellationToken cancellationToken = default) =>
        Verdict(await RunAsync(request.Command, ClassifierPrompt(request), cancellationToken));

    /// <summary>
    /// The answer of step 1, whichever of the two reasons for a run produced it. Read in one
    /// place on purpose: what counts as an answer must not depend on why the classifier was
    /// called.
    /// </summary>
    private static ClassifierVerdict Verdict(string answer)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            var category = ReadString(json.RootElement, "category");

            return category is null
                ? throw new InvalidOperationException(
                    $"classifier answered without a 'category': {Shorten(answer)}")
                : new ClassifierVerdict
                {
                    Category = category,
                    Reason = ReadString(json.RootElement, "reason") ?? string.Empty,
                };
        }
        catch (JsonException malformed)
        {
            throw new InvalidOperationException(
                $"classifier did not answer with JSON: {Shorten(answer)}",
                malformed);
        }
    }

    /// <summary>Step 2 of SPEC §10 — whatever the command printed becomes the report.</summary>
    public async Task<string> ExecuteAsync(
        ExecutorRequest request,
        CancellationToken cancellationToken = default) =>
        await RunAsync(request.Command, ExecutorPrompt(request), cancellationToken);

    /// <summary>
    /// SPEC §10: the text of the message, its author, the room, the <c>mentions_me</c> mark, the
    /// thread root when there is one, and every category with its description. The description
    /// is the only thing that tells the categories apart, so a list of bare names would not be
    /// the same input.
    /// </summary>
    private static string ClassifierPrompt(ClassifierRequest request)
    {
        var prompt = new StringBuilder()
            .AppendLine("Отнеси сообщение к одной из категорий.")
            .AppendLine("Ответь только JSON: { \"category\": \"<имя>\", \"reason\": \"<кратко>\" }.")
            .AppendLine($"Если ни одна не подходит, ответь category = \"{AgentCategory.Unclassified}\".")
            .AppendLine()
            .AppendLine("Категории:");

        foreach (var category in request.Categories)
        {
            prompt.AppendLine(
                CultureInfo.InvariantCulture,
                $"- {category.Name}: {category.Description}");
        }

        prompt.AppendLine()
            .AppendLine("Сообщение:")
            .Append(Describe(request.Message, request.Room));

        if (request.ThreadRoot is { } root)
        {
            prompt.AppendLine()
                .AppendLine("Корень треда:")
                .Append(Describe(root, request.Room));
        }

        return prompt.ToString();
    }

    /// <summary>
    /// The batch of one room over one period (SPEC §10). Both numbers travel into the prompt:
    /// how many messages went in and how many the period actually held — the classifier writes
    /// the report a human reads, and it cannot state completeness it was never told about.
    /// </summary>
    private static string DigestPrompt(DigestRequest request)
    {
        var prompt = new StringBuilder()
            .AppendLine("Собери сводку по комнате за период и отнеси её к одной из категорий.")
            .AppendLine("Ответь только JSON: { \"category\": \"<имя>\", \"reason\": \"<сводка>\" }.")
            .AppendLine($"Если ни одна не подходит, ответь category = \"{AgentCategory.Unclassified}\".")
            .AppendLine()
            .AppendLine("Категории:");

        foreach (var category in request.Categories)
        {
            prompt.AppendLine(
                CultureInfo.InvariantCulture,
                $"- {category.Name}: {category.Description}");
        }

        prompt.AppendLine()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"Комната: {request.Room.Fname ?? request.Room.Name ?? request.Room.Id} "
                + $"({RoomKinds.ToRaw(request.Room.Kind)})");

        // SPEC §10: the cut is not a detail to keep quiet about — «молча укоротить сводку значит
        // соврать о полноте», and the summary is written here, not by us.
        if (request.Messages.Count < request.AccumulatedMessages)
        {
            prompt.AppendLine(
                CultureInfo.InvariantCulture,
                $"Показано {request.Messages.Count} сообщений из "
                + $"{request.AccumulatedMessages} за период — пачка обрезана со старого края; "
                + $"скажи об этом в сводке.");
        }

        prompt.AppendLine().AppendLine("Сообщения:");
        foreach (var message in request.Messages)
        {
            prompt.Append(Describe(message, request.Room));
        }

        return prompt.ToString();
    }

    private static string ExecutorPrompt(ExecutorRequest request) =>
        new StringBuilder()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"Категория: {request.Category.Name} ({CategoryModes.ToRaw(request.Category.Mode)}) — "
                + $"{request.Category.Description}")
            .AppendLine()
            .AppendLine("Сообщение:")
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"id: {request.Message.Id}, комната: {request.Message.RoomId}, "
                + $"автор: {request.Message.Author}, время: {RocketTime.ToIso(request.Message.Ts)}")
            .AppendLine(request.Message.Text ?? string.Empty)
            .ToString();

    private static string Describe(CachedMessage message, Room room) =>
        new StringBuilder()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"id: {message.Id}, комната: {room.Fname ?? room.Name ?? room.Id} "
                + $"({RoomKinds.ToRaw(room.Kind)}), автор: {message.Author}, "
                + $"время: {RocketTime.ToIso(message.Ts)}, "
                + $"mentions_me: {(int)message.MentionsMe}")
            .AppendLine(message.Text ?? string.Empty)
            .ToString();

    /// <summary>
    /// One command, the prompt on its stdin, its stdout back. A non-zero exit code is an
    /// exception and never an empty report: SPEC §10 puts the text of the error into the row,
    /// and that is the only place the difference between "the agent said nothing" and "the agent
    /// never ran" survives.
    /// </summary>
    private async Task<string> RunAsync(string command, string prompt, CancellationToken cancellationToken)
    {
        var (file, arguments) = Split(command);

        var start = new ProcessStartInfo(file, arguments)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,

            // SPEC §11 sets the encoding of the client's own output for the same reason: the
            // answer travels between processes as bytes, and the console code page is not a
            // property of the data.
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            StandardInputEncoding = Encoding.UTF8,
        };

        using var process = Process.Start(start)
            ?? throw new InvalidOperationException($"'{command}' could not be started");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(_timeout);

        await process.StandardInput.WriteAsync(prompt.AsMemory(), deadline.Token);
        process.StandardInput.Close();

        // Both pipes are drained before waiting: a command that fills the error pipe while
        // nobody reads it blocks on the write and never reaches its own exit.
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var errors = process.StandardError.ReadToEndAsync(deadline.Token);

        try
        {
            await Task.WhenAll(output, errors);
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            Kill(process, command);
            throw new InvalidOperationException(
                $"'{command}' did not finish in {_timeout.TotalMinutes.ToString(CultureInfo.InvariantCulture)} minutes");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException(
                $"'{command}' exited with {process.ExitCode.ToString(CultureInfo.InvariantCulture)}: "
                + Shorten(errors.Result.Length > 0 ? errors.Result : output.Result));
        }

        return output.Result.Trim();
    }

    /// <summary>
    /// The command is taken as the user wrote it in the ini: the first word is the executable
    /// and the rest is the argument line, verbatim. Nothing here re-quotes or expands it —
    /// <c>settings.ini</c> is the user's own file, and a parser of our own would only differ
    /// from what he sees in the shell.
    /// </summary>
    private static (string File, string Arguments) Split(string command)
    {
        var trimmed = command.Trim();
        var space = trimmed.IndexOf(' ', StringComparison.Ordinal);

        return space < 0
            ? (trimmed, string.Empty)
            : (trimmed[..space], trimmed[(space + 1)..].TrimStart());
    }

    private void Kill(Process process, string command)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception failure) when (failure is InvalidOperationException or NotSupportedException)
        {
            // It exited between the timeout and the kill — there is nothing left to stop, and a
            // failed run is being recorded either way.
            _log.Write(LogLevel.Debug, $"'{command}' had already exited when the timeout fired");
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Shorten(string text)
    {
        var line = text.Trim();
        return line.Length <= ErrorTextLimit ? line : line[..ErrorTextLimit] + "…";
    }
}
