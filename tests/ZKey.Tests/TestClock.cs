namespace ZKey.Tests;

// A clock that only moves when a test says so.
sealed class TestClock : TimeProvider
{
    DateTimeOffset now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    public long UnixMilliseconds => now.ToUnixTimeMilliseconds();

    public void Advance(TimeSpan time) => now += time;

    public override DateTimeOffset GetUtcNow() => now;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => now.UtcTicks;
}

// A folder of its own for a test, gone when the test is over.
sealed class TestFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("zkey-tests-").FullName;

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, true);
        }
        catch (IOException)
        {
            // Left to the system's own cleaning of the temporary folder.
        }
    }
}
