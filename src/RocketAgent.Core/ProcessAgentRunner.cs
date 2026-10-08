using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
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
        //
        // docs/bugs/32: asked before the start, so a missing program is a sentence rather than
        // «An error occurred trying to start process 'cline' … Не удается найти указанный файл»,
        // which says what failed and nothing about what to do. Asked on every run and never
        // cached, so installing the program is enough and the watcher need not be restarted.
        if (!ExecutablePath.TryResolve(file, out var program))
        {
            throw new InvalidOperationException(
                $"программа '{file}' не найдена: на PATH её нет. Проверьте, что написано в "
                + $"settings.ini в секции [agent] — команда там пишется так же, как в терминале "
                + $"(«{command}»). Если программу надо поставить, поставьте: перезапускать вотчер "
                + "не нужно, следующий прогон попробует снова");
        }

        // SPEC §3: the prompt goes to stdin unless the command says where to put it. Measured on
        // a tool that documents piped stdin and does not see it: `cline --json` answered «JSON
        // output mode requires a prompt argument or piped stdin» to a pipe it was given, and
        // took the same prompt as an argument without complaint. A placeholder is the only way
        // for the user to say that, and it costs nothing to the commands that read stdin.
        var piped = !arguments.Contains(PromptPlaceholder, StringComparison.Ordinal);

        if (!piped)
        {
            // A batch wrapper cannot carry this prompt, and it loses the rest of it in silence —
            // which is worse than refusing. Measured: a .cmd forwarding %* to node received a
            // quoted three-line argument and passed on the first line alone, because cmd.exe
            // re-reads the command line and a newline ends a command there. The classifier then
            // got the instructions without the message and answered that no message was given.
            //
            // The way out is to skip the wrapper: an npm shim is node plus a script, and naming
            // those two directly keeps cmd.exe out of it.
            if (Batch(program) && prompt.Contains('\n', StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"'{Path.GetFileName(program)}' is a batch wrapper, and cmd.exe cuts a "
                    + $"multi-line argument at the first line — so {PromptPlaceholder} cannot "
                    + "reach it whole. Point the command at the program itself (for an npm tool, "
                    + "node plus the script under node_modules), or drop the placeholder and let "
                    + "the prompt go to stdin");
            }

            arguments = arguments.Replace(PromptPlaceholder, Quote(prompt), StringComparison.Ordinal);

            // A command line is a fixed-size buffer on Windows — 32767 characters including the
            // program — and the prompt carries a whole conversation (SPEC §10). Refused with a
            // sentence naming the way out, because the system's own error for this is «The
            // filename or extension is too long», which points at neither the prompt nor the
            // setting.
            if (arguments.Length > ArgumentsMaxChars)
            {
                throw new InvalidOperationException(
                    $"the prompt does not fit a command line ({arguments.Length.ToString(CultureInfo.InvariantCulture)} "
                    + $"characters, the limit is {ArgumentsMaxChars.ToString(CultureInfo.InvariantCulture)}) — "
                    + $"drop {PromptPlaceholder} from the command and the prompt goes to stdin instead");
            }
        }

        var start = new ProcessStartInfo(program, arguments)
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

        if (piped)
        {
            await process.StandardInput.WriteAsync(prompt.AsMemory(), deadline.Token);
        }

        // Closed either way: a command that waits on end of input would otherwise sit there
        // until the timeout, having already been given the prompt on its command line.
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

        return Said(output.Result, errors.Result);
    }

    /// <summary>
    /// What the command actually said, out of the two pipes it could have said it on
    /// (docs/bugs/05).
    ///
    /// Stdout is what a report is made of, and stderr is read only when there is nothing else at
    /// all. A command that exits zero having written only to its error pipe is otherwise a run
    /// that ends <c>done</c> with an empty report — and SPEC §10 has already been here: an empty
    /// report is indistinguishable from every other way a message goes unanswered, and the row
    /// is the only place that difference survives.
    ///
    /// Not a merge of the two. The classifier's answer is parsed as JSON, so a report that were
    /// stdout plus whatever a tool logged alongside it would break the step that works today in
    /// order to improve the one that fails.
    ///
    /// Public for the same reason <see cref="Verdict"/> is: the process around it is the half no
    /// test can cover, so the decision inside it is kept where one can.
    /// </summary>
    public static string Said(string output, string errors)
    {
        var said = output.Trim();

        return said.Length > 0 ? said : errors.Trim();
    }

    /// <summary>
    /// The command is taken as the user wrote it in the ini: the first word is the executable
    /// and the rest is the argument line, verbatim. Nothing here re-quotes or expands it —
    /// <c>settings.ini</c> is the user's own file, and a parser of our own would only differ
    /// from what he sees in the shell.
    /// </summary>
    /// <summary>
    /// Where the prompt goes in the command line, when the command wants it there rather than on
    /// stdin (SPEC §3). Spelled with braces because that is what such a placeholder looks like
    /// everywhere else, and it cannot collide with an option name.
    /// </summary>
    public const string PromptPlaceholder = "{prompt}";

    /// <summary>
    /// The widest argument line we will build. Windows takes 32767 characters including the
    /// program and its terminator; the rest of the room is left for the path of the program,
    /// which is resolved to a full one (<see cref="ExecutablePath"/>).
    /// </summary>
    public const int ArgumentsMaxChars = 32000;

    /// <summary>
    /// Whether the program is a batch wrapper — the one kind that cannot be given a multi-line
    /// argument, because <c>cmd.exe</c> re-reads the command line and a newline ends a command
    /// there.
    ///
    /// Public for the same reason <see cref="Quote"/> is: it is decidable from the name alone.
    /// </summary>
    public static bool Batch(string program) =>
        Path.GetExtension(program) is { Length: > 0 } extension
        && (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// One argument, quoted the way a command line wants it: the prompt is multi-line and holds
    /// quotes of its own, and both survive inside one argument only like this. The rule is the
    /// Windows one — a backslash matters only before a quote or at the end — and it is also what
    /// .NET applies when it parses this string into an argv elsewhere.
    ///
    /// Public for the same reason <see cref="Verdict"/> is: this half is decidable without
    /// starting a process, and the half that needs one cannot be tested at all.
    /// </summary>
    public static string Quote(string argument)
    {
        var quoted = new StringBuilder("\"");
        var backslashes = 0;

        foreach (var character in argument)
        {
            switch (character)
            {
                case '\\':
                    backslashes++;
                    break;

                case '"':
                    // Doubled, so that they stay backslashes rather than escaping the quote we
                    // are about to write ourselves.
                    quoted.Append('\\', (backslashes * 2) + 1).Append('"');
                    backslashes = 0;
                    break;

                default:
                    quoted.Append('\\', backslashes).Append(character);
                    backslashes = 0;
                    break;
            }
        }

        // The run before the closing quote is doubled for the same reason.
        return quoted.Append('\\', backslashes * 2).Append('"').ToString();
    }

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

        // Right to left, and one object at a time rather than "the first brace to the last one".
        // A command is free to print its own reasoning before the answer, and a model reasoning
        // about JSON writes braces while it does it — measured on a tool whose thinking read
        // «The JSON should be: {"category":"notice"…}» above the object it then printed. The
        // slice between the outermost braces of such an output is not JSON at all, so the
        // answer was reported as malformed while it sat there in plain sight.
        //
        // The last object wins because it is the answer: whatever came before it was the working
        // out. Objects that parse but carry neither a category nor a wrapper's payload are
        // stepped over — that is what the streaming output of a per-token reporter looks like.
        var bytes = Encoding.UTF8.GetBytes(text);
        JsonDocument? parsed = null;

        for (var at = bytes.Length - 1; at >= 0; at--)
        {
            if (bytes[at] != (byte)'{')
            {
                continue;
            }

            if (!TryObject(bytes.AsSpan(at), out var document, out var failure))
            {
                // Remembered, but only until something does parse: a brace inside prose is the
                // common case here, and reporting the first one as the reason would name the
                // reasoning rather than the answer.
                malformed ??= failure;
                continue;
            }

            if (ReadString(document.RootElement, "category") is not null
                || ReadString(document.RootElement, "result") is not null)
            {
                parsed?.Dispose();
                malformed = null;
                return document;
            }

            // Kept as the fallback so the diagnosis below can be about a real object — «answered
            // without a category» says more than «did not answer with JSON».
            if (parsed is null)
            {
                parsed = document;
            }
            else
            {
                document.Dispose();
            }
        }

        if (parsed is not null)
        {
            malformed = null;
        }

        return parsed;
    }

    /// <summary>
    /// One JSON object read from the start of <paramref name="utf8"/>, ignoring whatever follows
    /// it. <see cref="Utf8JsonReader"/> stops at the end of the value, which is what makes this
    /// work on output that holds several objects, or an object with prose after it.
    /// </summary>
    private static bool TryObject(
        ReadOnlySpan<byte> utf8,
        [NotNullWhen(true)] out JsonDocument? document,
        out JsonException? malformed)
    {
        malformed = null;

        try
        {
            var reader = new Utf8JsonReader(utf8, new JsonReaderOptions { AllowTrailingCommas = true });

            if (JsonDocument.TryParseValue(ref reader, out var value))
            {
                if (value.RootElement.ValueKind == JsonValueKind.Object)
                {
                    document = value;
                    return true;
                }

                value.Dispose();
            }
        }
        catch (JsonException failure)
        {
            malformed = failure;
        }

        document = null;
        return false;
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
