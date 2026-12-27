using System.Net.NetworkInformation;

namespace PeriDock.Desktop;

// During sign-in Windows may still be bringing up the network. Check the local
// interface state only. No connectivity URL, persistent listener or repeated HTTP.
internal static class StartupNetwork
{
    internal static Task<bool> WaitAsync(CancellationToken token) => Task.Run(() =>
        WaitAsync(NetworkInterface.GetIsNetworkAvailable, Task.Delay, token), token);

    internal static async Task<bool> WaitAsync(Func<bool> ready,
        Func<TimeSpan, CancellationToken, Task> delay, CancellationToken token)
    {
        for (int seconds = 2; ; seconds *= 2)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (ready()) return true;
            }
            // If Windows can't answer, allow the normal single version check.
            catch (Exception e) when (e is NetworkInformationException or NotSupportedException or UnauthorizedAccessException)
            {
                return true;
            }
            if (seconds > 16) return false;
            await delay(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false);
        }
    }
}
