namespace PodWin.Core.Shells;

/// <summary>Typed messages of the shell pipe. A message never carries a command line or a path to a program.</summary>
public abstract record ShellMessage;

/// <summary>Broker to PodWin, always the first message: the token the broker was started with.</summary>
public sealed record ShellBrokerHello(string Token) : ShellMessage;

/// <summary>
/// Lines the broker shows in its window. PodWin writes them in the person's language, because the broker has
/// no resources of its own.
/// </summary>
public sealed record ShellBrokerTexts(
    string Banner, string StartFailed, string ShellNotFound, string EarlyExit, string PressEnter);

/// <summary>PodWin to broker. The only message that carries container data.</summary>
public sealed record ShellStartMessage(
    string SessionName, string ContainerId, string ShellPath, ShellBrokerTexts Texts) : ShellMessage;

/// <summary>PodWin to broker: nothing was started. Show the text and wait for Enter.</summary>
public sealed record ShellDeclinedMessage(string Text, string PressEnter) : ShellMessage;

/// <summary>Broker to PodWin: <c>wslc</c> was started.</summary>
public sealed record ShellStartedMessage : ShellMessage;

/// <summary>Broker to PodWin: <c>wslc</c> could not be started.</summary>
public sealed record ShellStartFailedMessage : ShellMessage;

/// <summary>Broker to PodWin: <c>wslc</c> ended after the given time.</summary>
public sealed record ShellEndedMessage(int ExitCode, int ElapsedMilliseconds) : ShellMessage;
