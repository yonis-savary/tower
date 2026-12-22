namespace App.Infrastructure.Sandbox;

// The sandbox already runs a handler of this user, or as many as it can: the run waits its turn
public sealed class SandboxBusy(string message) : Exception(message);
