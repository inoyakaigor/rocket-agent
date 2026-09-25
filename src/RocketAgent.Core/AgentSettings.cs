using System.Globalization;
namespace RocketAgent.Core;

/// <summary>
/// The two parts of <c>settings.ini</c> the agent step lives on (SPEC §3): the <c>[agent]</c>
/// section with the two commands, and every <c>[category.*]</c> section.
///
/// Read apart from the reader settings on purpose — these sections belong to the watcher, and the
/// reader has no business knowing how a run is started (SPEC §1, §3).
/// </summary>
public sealed record AgentSettings
{
    /// <summary>The prefix of a category's section header — <c>[category.action]</c>.</summary>
    private const string CategoryPrefix = "category.";

    /// <summary><c>[agent] classifier</c> — step 1 of SPEC §10.</summary>
    public required string Classifier { get; init; }

    /// <summary><c>[agent] executor</c> — step 2 of SPEC §10.</summary>
    public required string Executor { get; init; }

    /// <summary>
    /// Every <c>[category.*]</c> of the file, in the order it was written in. The whole list goes
    /// into the classifier prompt — name plus description (SPEC §10).
    /// </summary>
    public required IReadOnlyList<AgentCategory> Categories { get; init; }

    /// <summary>
    /// Parses the sections above out of <c>settings.ini</c>. An unknown <c>mode</c> and a
    /// category without a <c>description</c> are both refusals: a quiet default would leave a
    /// category that either does the wrong thing or cannot be told apart by the classifier, and
    /// neither mistake shows up anywhere near the file that caused it (SPEC §3).
    /// </summary>
    /// <summary>
    /// How long one run of the classifier or the executor may take before it is given up on
    /// (SPEC §3, §10). Thirty by default, which is what was hard-coded before it was a setting.
    ///
    /// The queue is processed one run at a time, so this is also how long one stuck command can
    /// hold everything behind it. Worth lowering: the log says a real run takes 15 to 28 seconds.
    /// Note that the database cannot answer this question — <c>started_at</c> is stamped when the
    /// run is queued, not when it starts, so what it shows is mostly waiting.
    /// </summary>
    public int TimeoutMinutes { get; init; } = 30;

    /// <summary>
    /// <c>[agent] auto_modes</c> — which of the four modes the watcher may carry out on its own
    /// (docs/bugs/22). A run whose category turns out to be in some other mode stops after the
    /// classifier, ends <see cref="RunStatus.WaitingUser"/> and says so in its report.
    ///
    /// The point is turning the categories on <b>gradually</b>, because the trust they need is
    /// not the same: <c>digest</c> reads and retells, <c>notify</c> ends in a line of text and a
    /// toast, but <c>execute</c> lets a message from a chat set the agent going, and that is
    /// switched on deliberately or not at all. With this key the middle ground exists — the
    /// classifier still names a category and still explains itself, so the person can read what
    /// the agent <em>would</em> have done before allowing it to.
    ///
    /// A list of modes and not a flag per category: there are four modes and SPEC §10 keeps that
    /// list closed, while categories are added by whoever edits the file — a policy written per
    /// category would have to be written again for every category added.
    ///
    /// The default leaves <c>execute</c> and <c>ask</c> out, which is the request this key comes
    /// from. That does change what an existing settings.ini does, and on purpose: the change is
    /// visible in every run it stops, by name, in the report.
    /// </summary>
    public IReadOnlyList<CategoryMode> AutoModes { get; init; } = [CategoryMode.Digest, CategoryMode.Notify];

    /// <summary>
    /// <c>[agent] working_dir</c> — the directory both steps of SPEC §10 are started in, and the
    /// user's home folder by default.
    ///
    /// It used to be inherited from the watcher, which means it was wherever the watcher happened
    /// to be launched from — a build output folder when started by hand, <c>system32</c> under a
    /// Scheduled Task. Neither is a place to run an agent in: what it sees around it is part of
    /// its input, and "whatever the parent's shell had open" is not a decision anybody made.
    ///
    /// Home is the default because it is the one directory that exists on all three platforms,
    /// belongs to the user, and holds nothing in particular — the agent reads what it is told to
    /// read. Pointing this at the project a message is about is the eventual aim (docs/bugs/05),
    /// and a key is what makes that a change of one line rather than of the code.
    /// </summary>
    public string WorkingDirectory { get; init; } =
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>
    /// The command step 2 is started with for this category: <see cref="Executor"/> plus that
    /// category's <see cref="AgentCategory.ExecutorArgs"/> (SPEC §10).
    ///
    /// Composed here rather than at the process, because which permissions a run carries is
    /// decidable without starting anything, and that is exactly the part a test must be able to
    /// see. A category that grants nothing gets the command untouched — down to the absence of a
    /// trailing space, so the ini's own line is what shows up in a log or a process list.
    /// </summary>
    public string ExecutorFor(AgentCategory category) =>
        category.ExecutorArgs.Length == 0 ? Executor : $"{Executor} {category.ExecutorArgs}";

    public static AgentSettings Read(string path)
    {
        if (!File.Exists(path))
        {
            throw new CacheUnavailableException(
                $"settings file '{path}' is missing — the watcher writes the layout of SPEC §2");
        }

        var sections = Parse(path);

        // SPEC §10: the [agent] section is required, exactly like the token. Working quietly
        // "without agents" would switch off half of what this client is for, and nothing in the
        // running system would say so.
        var agent = sections
            .FirstOrDefault(section => section.Name.Equals("agent", StringComparison.OrdinalIgnoreCase))
            .Values
            ?? throw new CacheUnavailableException(
                $"settings.ini '{path}' has no [agent] section — the watcher does not start "
                + "without the classifier and the executor (SPEC §3, §10)");

        return new AgentSettings
        {
            Classifier = Command(agent, "classifier"),
            Executor = Command(agent, "executor"),

            // Optional, unlike the two commands: its absence is the behaviour that existed
            // before the key did, and refusing to start over a missing ceiling would be
            // backwards (SPEC §3).
            TimeoutMinutes = Minutes(agent, "timeout_minutes"),
            WorkingDirectory = Directory(agent, "working_dir"),
            AutoModes = Modes(agent, "auto_modes"),
            Categories = sections
                .Where(section => section.Name.StartsWith(CategoryPrefix, StringComparison.OrdinalIgnoreCase))
                .Select(section => Category(section.Name[CategoryPrefix.Length..], section.Values))
                .ToList(),
        };
    }

    /// <summary>
    /// A minute count from the <c>[agent]</c> section, or the default when it is absent. A value
    /// that is not a positive number is a refusal and never a silent fallback: a mistyped
    /// ceiling that quietly became thirty minutes is a ceiling nobody would notice was wrong.
    /// </summary>
    /// <summary>
    /// A directory from the <c>[agent]</c> section, the default when the key is absent, and a
    /// refusal when it names a folder that is not there (SPEC §3).
    ///
    /// Environment variables in the value are expanded, so the file can say
    /// <c>%USERPROFILE%</c> on Windows and stay readable. A path that does not exist is a
    /// refusal and not a quiet fallback to home: the agent would then run somewhere the file
    /// does not mention, which is the failure this key exists to end.
    /// </summary>
    private static string Directory(IReadOnlyDictionary<string, string> agent, string key)
    {
        if (!agent.TryGetValue(key, out var value) || value.Length == 0)
        {
            return Fallback.WorkingDirectory;
        }

        var path = Environment.ExpandEnvironmentVariables(value);

        return System.IO.Directory.Exists(path)
            ? path
            : throw new CacheUnavailableException(
                $"settings.ini has an '[agent] {key}' that is not a directory: '{path}' (SPEC §3)");
    }

    /// <summary>
    /// The defaults this record declares, so an optional key falls back on the same value the
    /// property does and the two cannot drift apart.
    /// </summary>
    private static AgentSettings Fallback { get; } = new()
    {
        Classifier = string.Empty,
        Executor = string.Empty,
        Categories = [],
    };

    /// <summary>
    /// The modes the watcher is allowed to carry out, read as a comma-separated list
    /// (docs/bugs/22). An absent key takes the default; a key written with nothing after it
    /// means <b>none</b>, which is a state worth being able to ask for — the classifier still
    /// runs, and the person reads the verdicts before letting anything act on them.
    ///
    /// An unknown word is a refusal for the same reason a category's <c>mode</c> is: this key
    /// decides whether the step that acts outward is reached, and a typo quietly dropping
    /// <c>execute</c> from the list — or quietly leaving it in — is the mistake nobody would see
    /// until it had already happened (SPEC §3, §10).
    /// </summary>
    private static IReadOnlyList<CategoryMode> Modes(
        IReadOnlyDictionary<string, string> agent,
        string key)
    {
        if (!agent.TryGetValue(key, out var value))
        {
            return Fallback.AutoModes;
        }

        var modes = new List<CategoryMode>();

        foreach (var word in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!CategoryModes.TryParse(word, out var parsed))
            {
                throw new CacheUnavailableException(
                    $"settings.ini has an unknown mode '{word}' in '[agent] {key}' — one of "
                    + "execute, ask, notify, digest (SPEC §3)");
            }

            // A mode written twice is the same permission, not two: the list is a set, and
            // saying so here keeps the report from ever reading «execute, execute».
            if (!modes.Contains(parsed))
            {
                modes.Add(parsed);
            }
        }

        return modes;
    }

    private static int Minutes(IReadOnlyDictionary<string, string> agent, string key)
    {
        if (!agent.TryGetValue(key, out var value))
        {
            return new AgentSettings
            {
                Classifier = string.Empty,
                Executor = string.Empty,
                Categories = [],
            }.TimeoutMinutes;
        }

        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var minutes)
            && minutes > 0
            ? minutes
            : throw new CacheUnavailableException(
                $"settings.ini has an unusable '[agent] {key}': '{value}' (SPEC §3)");
    }

    /// <summary>
    /// The sections of the file in the order it wrote them — a list and not a dictionary,
    /// because SPEC §10 hands the classifier the whole list of categories, and an order decided
    /// by a hash would reorder the prompt for no reason a reader of the ini could see.
    /// </summary>
    private static List<(string Name, Dictionary<string, string> Values)> Parse(string path)
    {
        var sections = new List<(string Name, Dictionary<string, string> Values)>();
        var current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();

            // A `;` is only a comment when it opens the line. SPEC §3 puts one inside the
            // description of `notice` itself, and cutting the value there would hand the
            // classifier half a sentence — the rule that holds for the numbers of [watcher] must
            // not be carried over to free text (SPEC §3, §10).
            if (line.Length == 0 || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                current = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                sections.Add((line[1..^1].Trim(), current));
            }
            else if (line.IndexOf('=', StringComparison.Ordinal) is var at and > 0)
            {
                current[line[..at].Trim()] = line[(at + 1)..].Trim();
            }
        }

        return sections;
    }

    private static string Command(IReadOnlyDictionary<string, string> agent, string key) =>
        agent.TryGetValue(key, out var value) && value.Length > 0
            ? value
            : throw new CacheUnavailableException(
                $"settings.ini has no '[agent] {key}' — the watcher does not start without it (SPEC §3, §10)");

    private static AgentCategory Category(string name, IReadOnlyDictionary<string, string> values)
    {
        // SPEC §10: the description is the only thing the classifier tells the categories apart
        // by, so a category without one cannot be chosen on any grounds and is not a category.
        if (!values.TryGetValue("description", out var description) || description.Length == 0)
        {
            throw new CacheUnavailableException(
                $"category '{name}' in settings.ini has no description — the classifier has "
                + "nothing to tell it apart by (SPEC §3, §10)");
        }

        if (!values.TryGetValue("mode", out var mode) || mode.Length == 0)
        {
            throw new CacheUnavailableException(
                $"category '{name}' in settings.ini has no mode — one of execute, ask, notify, "
                + "digest (SPEC §3)");
        }

        if (!CategoryModes.TryParse(mode, out var parsed))
        {
            throw new CacheUnavailableException(
                $"category '{name}' in settings.ini has an unknown mode '{mode}' — one of "
                + "execute, ask, notify, digest (SPEC §3)");
        }

        return new AgentCategory
        {
            Name = name,
            Description = description,
            Mode = parsed,

            // Optional, and empty by default: an absent key is the behaviour that existed before
            // it did — the executor started with nothing appended (SPEC §3).
            ExecutorArgs = values.GetValueOrDefault("executor_args", string.Empty).Trim(),
        };
    }
}
