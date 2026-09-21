using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace RocketAgent.Core;

/// <summary>
/// The real <see cref="IAgentRunner"/>: the <c>[agent]</c> command of SPEC §3 started as an
/// external process, the prompt on its stdin and the answer read off its stdout.
///
/// This is the half of SPEC §10 that mostly no test covers, and deliberately so — queueing,
/// statuses and which step may run at all are decidable without a process, and a test that had
/// to start <c>claude -p</c> to check them would be checking the machine. What is left here is
/// therefore kept as thin as it can be: assemble a prompt, run one command, read one answer.
/// Reading the answer is the one part of it that needs no process, so that part —
/// <see cref="Verdict"/> — is public and is tested.
/// </summary>
public sealed class ProcessAgentRunner : IAgentRunner
{
    /// <summary>How much of a command's own output is quoted back in an error.</summary>
    private const int ErrorTextLimit = 500;

    private readonly ILogSink _log;
    private readonly TimeSpan _timeout;

    /// <summary>
    /// <c>[agent] working_dir</c> — where both steps are started (SPEC §3, §10). A property of
    /// how the process is launched rather than of the request, so it lives here and not in
    /// <see cref="ClassifierRequest"/>: what the agent sees around it must not depend on which
    /// message it was handed.
    /// </summary>
    private readonly string _workingDirectory;

    /// <summary>
    /// The timeout is the runner's and not the command's, because a command that never exits
    /// would otherwise hold the run at <c>running</c> forever, and SPEC §10 has no status for
    /// "still going since yesterday" — a stuck step has to become a <c>failed</c> row with a
    /// reason in it.
    /// </summary>
    public ProcessAgentRunner(ILogSink log, TimeSpan? timeout = null, string? workingDirectory = null)
    {
        _log = log;
        _timeout = timeout ?? TimeSpan.FromMinutes(30);

        // Inherited from this process when nobody says otherwise, which is what it always did.
        _workingDirectory = workingDirectory ?? string.Empty;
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
    ///
    /// Public because this is the half of SPEC §10 that is decidable without a process: which
    /// shapes count as an answer, and which are a failed run with which diagnosis, are
    /// properties of the text alone, and a test can simply hand it the text.
    /// <see cref="RunAsync"/> is the other half and cannot be tested at all without starting the
    /// user's own command — so the seam between the two is exactly where the tests stop, and
    /// this side of it has to be reachable from them.
    /// </summary>
    public static ClassifierVerdict Verdict(string answer)
    {
        using var json = ObjectIn(answer, out var malformed) ?? throw NotJson(answer, malformed);
        var root = json.RootElement;

        if (ReadString(root, "category") is { } category)
        {
            return new ClassifierVerdict
            {
                Category = category,
                Reason = ReadString(root, "reason") ?? string.Empty,
            };
        }

        // An answer that names no category may still be carrying one: a command is free to
        // report its own run around the model's text, and the conventional name for the payload
        // of such a report is 'result'. The rule is stated over the shape and not over any one
        // command on purpose — the command comes from the user's settings.ini, and this client
        // is not supposed to know which vendor he pointed it at, so "no category of its own but
        // a string payload called 'result'" is what identifies a wrapper here, not the name of
        // the program that printed it.
        //
        // Exactly one level is unwrapped. A rule that recursed would keep digging through
        // arbitrary nesting after anything that looks like a category, which turns a malformed
        // answer into a search — and a category found four levels down inside something we do
        // not understand is a guess, which §10 refuses to make.
        if (ReadString(root, "result") is not { } payload)
        {
            throw NoCategory(answer);
        }

        // A wrapper that marks its own run as failed has already said why, in that same payload:
        // a rate limit, a refusal, an upstream error. That text is the whole of what is known
        // about the failure, and it must travel out as itself — diagnosing it as a missing
        // 'category' points a reader at the prompt and the category list, which are both fine.
        if (root.TryGetProperty("is_error", out var failed) && failed.ValueKind == JsonValueKind.True)
        {
            throw new InvalidOperationException(
                $"classifier reported a failed run: {Shorten(payload)}");
        }

        using var inner = ObjectIn(payload, out var innerMalformed)
            ?? throw NotJson(payload, innerMalformed);

        return ReadString(inner.RootElement, "category") is { } wrapped
            ? new ClassifierVerdict
            {
                Category = wrapped,
                Reason = ReadString(inner.RootElement, "reason") ?? string.Empty,
            }
            : throw NoCategory(payload);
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

        // SPEC §9, §10: before the message, because that is the order it was said in — and
        // because the last line of a dialogue is what the message usually is.
        if (request.Conversation.Count > 0)
        {
            prompt.AppendLine()
                .AppendLine(
                    "Разговор до этого сообщения (это личная переписка, оценивай её целиком, "
                    + "а не только последнюю реплику):");

            foreach (var earlier in request.Conversation)
            {
                prompt.Append(Describe(earlier, request.Room));
            }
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

    /// <summary>
    /// What the executor is told about the world it runs in, over and above the message.
    ///
    /// Every line came out of a measurement. The session is not interactive because the watcher
    /// has no console and will have less of one under a Scheduled Task — an agent that did not
    /// know answered "ОТКАЗ: команда требует подтверждения" and stopped. <c>glab</c> is already
    /// authorised and holds its own token, measured with stdin closed, so an agent that does not
    /// know asks for a credential nobody is allowed to hand it. An expired SSO session is the one
    /// failure only a person can clear, and the wrong reaction — retrying paths, regenerating
    /// keys — is the one people actually have. And it cannot answer in the chat: SPEC §1 makes
    /// this client read-only towards Rocket.Chat, while a real agent asked what it would do put
    /// "reply to the room" at the end of its plan.
    ///
    /// Public so a test can read it without starting a process, for the same reason
    /// <see cref="Verdict"/> is (SPEC §10).
    /// </summary>
    public static string ExecutorPrompt(ExecutorRequest request)
    {
        var prompt = new StringBuilder()
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"Категория: {request.Category.Name} ({CategoryModes.ToRaw(request.Category.Mode)}) — "
                + $"{request.Category.Description}");

        // SPEC §9: this step acts, so a conversation it cannot see is the surest way to have it
        // act on the wrong thing — the last line of an exchange is often «спасибо».
        if (request.Conversation.Count > 0)
        {
            prompt.AppendLine()
                .AppendLine("Разговор до этого сообщения (личная переписка, целиком):");

            foreach (var earlier in request.Conversation)
            {
                prompt.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"id: {earlier.Id}, автор: {earlier.Author}, "
                    + $"время: {RocketTime.ToIso(earlier.Ts)}");
                prompt.AppendLine(earlier.Text ?? string.Empty);
            }
        }

        return prompt
            .AppendLine()
            .AppendLine("Сообщение:")
            .AppendLine(
                CultureInfo.InvariantCulture,
                $"id: {request.Message.Id}, комната: {request.Message.RoomId}, "
                + $"автор: {request.Message.Author}, время: {RocketTime.ToIso(request.Message.Ts)}")
            .AppendLine(request.Message.Text ?? string.Empty)
            .AppendLine()
            .AppendLine(Conditions)
            .ToString();
    }

    /// <summary>
    /// The standing conditions of every executor run. Kept apart from the prompt above so that
    /// what is true of the machine is written once, and reads as rules rather than as part of
    /// somebody's message.
    /// </summary>
    private const string Conditions = """
        Условия работы:

        - Сессия неинтерактивная: stdin закрыт, спросить подтверждения не у кого, ответа никто
          не введёт. Команда, которая ждёт ввода, зависнет до таймаута.
        - Всё, что требует человека — подтверждение, пароль, вход в браузере, — не пытайся
          сделать. Опиши в отчёте, что именно нужно сделать руками, и на этом остановись.
          Отчёт и есть результат работы: его прочитает человек.
        - `glab` уже авторизован на этой машине и держит свой токен; отдельный токен тебе не
          нужен и просить его не надо. `glab api ...` работает как есть.
        - `ERROR: Cannot find valid SSO session` — это истёкшая SAML-сессия группы, живёт около
          суток. Ключи и пути тут ни при чём, перегенерация не поможет. Скажи в отчёте, что
          нужно открыть страницу группы в браузере и залогиниться, и остановись.
        - Ответить в чат нельзя: клиент только читает Rocket.Chat и ничего туда не отправляет.
          Не планируй ответ собеседнику — пиши в отчёт.
        """;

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

        // SPEC §3: the command is written the way it is typed in a terminal, so the name is
        // resolved the way a shell resolves it — see ExecutablePath for what happens otherwise.
        var start = new ProcessStartInfo(ExecutablePath.Resolve(file), arguments)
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

            // SPEC §3, §10: not inherited from the watcher. Inherited meant "wherever the watcher
            // was launched from" — a build output folder by hand, system32 under a Scheduled
            // Task — and what an agent sees around it is part of its input.
            WorkingDirectory = _workingDirectory,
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

        // A quoted first word, the way a shell takes it: the program sits under a path with a
        // space in it, so the first space is not where the command ends. Without this the only
        // way to configure such a program is not to have one.
        if (trimmed.StartsWith('"') && trimmed.IndexOf('"', 1) is var closing && closing > 1)
        {
            return (trimmed[1..closing], trimmed[(closing + 1)..].TrimStart());
        }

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

    /// <summary>
    /// The single <c>{…}</c> block a piece of text holds, or <see langword="null"/> when it
    /// holds none that parses. Taken from the first <c>{</c> to the last <c>}</c>, which is what
    /// steps over a markdown fence and over the words a model writes around its own answer:
    /// neither a fence nor prose is a second candidate object, so there is nothing to choose
    /// between and no guessing involved.
    /// </summary>
    private static JsonDocument? ObjectIn(string text, out JsonException? malformed)
    {
        malformed = null;

        var start = text.IndexOf('{', StringComparison.Ordinal);
        var end = text.LastIndexOf('}');

        if (start < 0 || end < start)
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(text[start..(end + 1)]);
        }
        catch (JsonException failure)
        {
            malformed = failure;
            return null;
        }
    }

    private static InvalidOperationException NotJson(string text, Exception? cause) =>
        new($"classifier did not answer with JSON: {Shorten(text)}", cause);

    private static InvalidOperationException NoCategory(string text) =>
        new($"classifier answered without a 'category': {Shorten(text)}");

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
