using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Threading;
using AgentSessionTracker.Core;
using AgentSessionTracker.Wpf;
using AgentSessionTracker.Wpf.ViewModels;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace AgentSessionTracker.Tests
{
    [TestClass]
    public class MainWindowBindingTests
    {
        [TestMethod]
        public void MainWindow_InitializesAgentTracePreviewBindingsOnStartup()
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                MainWindow window = null;
                try
                {
                    window = new MainWindow
                    {
                        DataContext = new MainWindowViewModel(new InMemoryRepository()),
                        ShowInTaskbar = false,
                        ShowActivated = false,
                        Opacity = 0
                    };

                    window.Show();
                    window.UpdateLayout();
                    Dispatcher.CurrentDispatcher.Invoke(
                        DispatcherPriority.DataBind, new Action(() => { }));
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
                finally
                {
                    try
                    {
                        if (window != null)
                        {
                            window.Close();
                        }
                    }
                    catch (Exception exception)
                    {
                        if (failure == null)
                        {
                            failure = exception;
                        }
                    }

                    try
                    {
                        Dispatcher.CurrentDispatcher.InvokeShutdown();
                    }
                    catch (Exception exception)
                    {
                        if (failure == null)
                        {
                            failure = exception;
                        }
                    }
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.IsBackground = true;
            thread.Start();

            Assert.IsTrue(thread.Join(TimeSpan.FromSeconds(10)), "WPF startup thread did not finish.");
            if (failure != null)
            {
                ExceptionDispatchInfo.Capture(failure).Throw();
            }
        }

        private sealed class InMemoryRepository : IAgentSessionRepository
        {
            public AgentSessionData Load()
            {
                return new AgentSessionData();
            }

            public void Save(AgentSessionData data)
            {
            }
        }
    }
}
