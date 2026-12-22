namespace App.Domain.Events.Types;

public interface IEventTypeSource
{
    string Name { get; }


    Task<IReadOnlyList<string>> TypesOf(long workspace);
}
