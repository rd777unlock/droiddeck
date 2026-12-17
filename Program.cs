namespace DeviceHub;

internal static class Program
{
    internal const string SingleInstanceMutexName = @"Local\DroidDeck_SingleInstance";
    internal const string ActivateEventName = @"Local\DroidDeck_Activate";

    [STAThread]
    private static void Main(string[] args)
    {
        var startMinimized = args.Contains("--minimized", StringComparer.OrdinalIgnoreCase);
        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out var createdNew);
        if (!createdNew)
        {
            if (!startMinimized)
            {
                try
                {
                    using var activate = EventWaitHandle.OpenExisting(ActivateEventName);
                    activate.Set();
                }
                catch { }
            }
            return;
        }

        using var activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(startMinimized, activateEvent));
    }
}
