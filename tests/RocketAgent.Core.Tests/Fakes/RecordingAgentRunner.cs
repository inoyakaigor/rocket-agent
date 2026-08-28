namespace RocketAgent.Core.Tests.Fakes;

/// <summary>
/// The external command of <c>[agent]</c> without a process (SPEC §10). Records what each step
/// was asked to do and in which order, so "the executor never runs before the classifier has
/// answered" and "this step did not run at all" are both observable.
/// </summary>
internal sealed class RecordingAgentRunner : IAgentRunner
{
    public const string Classify = "classify";

    public const string Digest = "digest";

    public const string Execute = "execute";

    public List<ClassifierRequest> Classified { get; } = [];

    /// <summary>Every batch step 1 was handed for a whole room (SPEC §10).</summary>
    public List<DigestRequest> Digested { get; } = [];

    public List<ExecutorRequest> Executed { get; } = [];

    /// <summary>
    /// The two steps interleaved — <see cref="Classify"/> and <see cref="Execute"/> in the order
    /// they were entered.
    /// </summary>
    public List<string> Calls { get; } = [];

    /// <summary>What step 1 answers, unless <see cref="OnClassify"/> is set.</summary>
    public ClassifierVerdict Verdict { get; set; } = new() { Category = "action", Reason = "надо сделать" };

    /// <summary>What step 2 answers.</summary>
    public string Report { get; set; } = "готово: ветка собрана, тесты зелёные";

    /// <summary>
    /// Lets a test look at the world from inside step 1 — that is the only place where "the row
    /// is <c>running</c> while the classifier works" can be seen (SPEC §10).
    /// </summary>
    public Func<ClassifierRequest, ClassifierVerdict>? OnClassify { get; set; }

    /// <summary>What step 1 answers over a batch. Its own value, so a test can tell the two
    /// reasons for a run apart by what came back.</summary>
    public ClassifierVerdict DigestVerdict { get; set; } =
        new() { Category = "digest", Reason = "за сутки: три релиза и один откат" };

    public Exception? ClassifierFailure { get; set; }

    public Exception? ExecutorFailure { get; set; }

    public Task<ClassifierVerdict> ClassifyAsync(
        ClassifierRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(Classify);
        Classified.Add(request);

        return ClassifierFailure is null
            ? Task.FromResult(OnClassify?.Invoke(request) ?? Verdict)
            : Task.FromException<ClassifierVerdict>(ClassifierFailure);
    }

    public Task<ClassifierVerdict> ClassifyDigestAsync(
        DigestRequest request,
        CancellationToken cancellationToken = default)
    {
        Calls.Add(Digest);
        Digested.Add(request);

        return ClassifierFailure is null
            ? Task.FromResult(DigestVerdict)
            : Task.FromException<ClassifierVerdict>(ClassifierFailure);
    }

    public Task<string> ExecuteAsync(ExecutorRequest request, CancellationToken cancellationToken = default)
    {
        Calls.Add(Execute);
        Executed.Add(request);

        return ExecutorFailure is null
            ? Task.FromResult(Report)
            : Task.FromException<string>(ExecutorFailure);
    }
}
