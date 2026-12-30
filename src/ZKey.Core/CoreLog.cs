namespace ZKey;

// Where this library reports what went wrong without stopping it: a file that could not be
// read or written. The app sends it to the system log; without a sink it goes nowhere.
public static class CoreLog
{
    public static Action<string, string>? Sink { get; set; }

    internal static void Warn(string tag, string message) => Sink?.Invoke(tag, message);
}
