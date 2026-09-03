namespace RocketAgent.Core;

/// <summary>
/// The command line one toast is shown by, on the two systems where the toast is an external
/// command (SPEC §2). The showing itself is the same code for both — see
/// <see cref="CommandToastDisplay"/> — because only the strings differ.
/// </summary>
public interface IToastCommand
{
    ExternalCommand For(Notification notification);
}
