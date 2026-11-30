using System.Runtime.ExceptionServices;
using System.Windows.Threading;

namespace CastleOverlayV2.Tests;

/// <summary>
/// WPF controls (the chart) can only be created on a single threaded apartment thread.
/// Tests that build a PlotManager run their body here.
/// </summary>
internal static class Sta
{
    public static void Run(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                test();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    /// <summary>Lets WPF finish layout, as the old tests did with DoEvents.</summary>
    public static void Flush() =>
        Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
}
