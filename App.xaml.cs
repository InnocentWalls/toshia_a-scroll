using System;
using System.Threading;
using System.Windows;

namespace ToshiaScroll
{
    /// <summary>
    /// Application entry point enforcing a single mascot instance.
    /// </summary>
    public partial class App : Application
    {
        private const string SingleInstanceMutexName = "ToshiaScroll_SingleInstance_Mutex";
        private Mutex? _singleInstanceMutex;
        private bool _ownsMutex;

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            _singleInstanceMutex = new Mutex(true, SingleInstanceMutexName, out _ownsMutex);
            if (!_ownsMutex)
            {
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
                Shutdown();
                return;
            }

            MainWindow window = new MainWindow();
            MainWindow = window;
            window.Show();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            if (_singleInstanceMutex != null)
            {
                if (_ownsMutex)
                {
                    try
                    {
                        _singleInstanceMutex.ReleaseMutex();
                    }
                    catch (ApplicationException)
                    {
                        // Ignore if already released on another thread during shutdown.
                    }
                }

                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;
            }

            base.OnExit(e);
        }
    }
}
