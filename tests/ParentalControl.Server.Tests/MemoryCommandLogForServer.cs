using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Server.Tests;

/// <summary>A command log in memory, for the checks of the PC in the server tests.</summary>
public sealed class MemoryCommandLogForServer : IServerCommandLog
{
    private readonly HashSet<string> _ids = [];

    public bool TryRecord(ServerCommand command) => _ids.Add(command.CommandId);
}
