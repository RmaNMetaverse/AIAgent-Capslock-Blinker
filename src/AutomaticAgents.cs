using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Threading;

namespace AIAgentCapslockBlinker
{
    internal enum ConnectionState { Checking, NotDetected, Connected, SetupUnavailable }

    internal sealed class AutomaticAgents : IDisposable
    {
        private readonly AgentIntegration[] integrations;
        private readonly string executable;
        private readonly AgentDiscovery discovery;
        private readonly Timer timer;
        private readonly object disposalLock = new object();
        private volatile ConnectionState[] states;
        private volatile bool disposed;

        internal AutomaticAgents(AgentIntegration[] integrations, AgentDiscovery discovery, string executable)
        {
            this.integrations = integrations;
            this.discovery = discovery;
            this.executable = executable;
            states = new ConnectionState[integrations.Length];
            timer = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(0, Timeout.Infinite);
        }

        internal ConnectionState[] States { get { return states; } }

        private void Poll(object state)
        {
            try { states = Connect(integrations, discovery.FindInstalled(), executable); }
            catch (System.ComponentModel.Win32Exception) { }
            finally
            {
                if (!disposed)
                {
                    try { timer.Change(TimeSpan.FromSeconds(15), Timeout.InfiniteTimeSpan); }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        internal static ConnectionState[] Connect(AgentIntegration[] integrations, ISet<string> detected, string executable)
        {
            var result = new ConnectionState[integrations.Length];
            for (int index = 0; index < integrations.Length; index++)
            {
                AgentIntegration integration = integrations[index];
                bool installed = detected.Contains(integration.Provider);
                try
                {
                    result[index] = integration.ConnectIfPresent(executable, installed)
                        ? ConnectionState.Connected : ConnectionState.NotDetected;
                }
                catch (ArgumentException) { result[index] = Unavailable(installed); }
                catch (InvalidOperationException) { result[index] = Unavailable(installed); }
                catch (SecurityException) { result[index] = Unavailable(installed); }
                catch (IOException) { result[index] = Unavailable(installed); }
                catch (UnauthorizedAccessException) { result[index] = Unavailable(installed); }
            }
            return result;
        }

        private static ConnectionState Unavailable(bool installed)
        {
            return installed ? ConnectionState.SetupUnavailable : ConnectionState.NotDetected;
        }

        public void Dispose()
        {
            lock (disposalLock)
            {
                if (disposed) return;
                disposed = true;
                using (var stopped = new ManualResetEvent(false))
                {
                    if (timer.Dispose(stopped)) stopped.WaitOne();
                }
            }
        }
    }
}
