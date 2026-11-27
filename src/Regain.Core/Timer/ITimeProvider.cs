namespace Regain.Core.Timer;

public interface ITimeProvider
{
    DateTimeOffset UtcNow { get; }
    DateTime LocalNow { get; }
}

public sealed class SystemTimeProvider : ITimeProvider
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
    public DateTime LocalNow => DateTime.Now;
}
