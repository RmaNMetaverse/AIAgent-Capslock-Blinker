using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
#if !PORTABLE
using System.Web.Script.Serialization;
#endif

namespace AIAgentCapslockBlinker
{
    internal sealed class TurnMonitor : IDisposable
    {
        private static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(30);
        private readonly string sessions;
        private readonly string database;
        private readonly string locks;
        private readonly string hookActivity;
        private readonly HashSet<string> indexedActivity = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Rollout> rollouts =
            new Dictionary<string, Rollout>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> pending = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object pendingLock = new object();
        private readonly object disposalLock = new object();
        private readonly Timer timer;
        private FileSystemWatcher watcher;
        private DateTime nextScan;
        private DateTime nextIndexRead;
        private DateTime lastIndexRead;
        private volatile int activeCount;
        private volatile int hookActiveCount;
        private volatile bool ready;
        private volatile bool unavailable;
        private volatile bool disposed;

        internal TurnMonitor(string sessions, string hookActivity = null)
        {
            this.sessions = sessions;
            this.hookActivity = hookActivity;
            string home = Path.GetDirectoryName(sessions);
            database = Path.Combine(home, "thread_history_1.sqlite");
            locks = Path.Combine(home, "thread-writer-locks");
            timer = new Timer(Poll, null, Timeout.Infinite, Timeout.Infinite);
            timer.Change(0, Timeout.Infinite);
        }

        internal int ActiveCount { get { return activeCount + hookActiveCount; } }
        internal bool Ready { get { return ready; } }
        internal bool Unavailable { get { return unavailable; } }

        private void Poll(object state)
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                if (hookActivity != null) hookActiveCount = AgentActivity.Count(hookActivity, now);
                Update(now);
                unavailable = false;
            }
            catch (IOException) { unavailable = true; }
            catch (UnauthorizedAccessException) { unavailable = true; }
            finally
            {
                ready = true;
                if (!disposed)
                {
                    try { timer.Change(300, Timeout.Infinite); }
                    catch (ObjectDisposedException) { }
                }
            }
        }

        private void Update(DateTime now)
        {
            if (watcher == null && Directory.Exists(sessions))
            {
                watcher = new FileSystemWatcher(sessions, "rollout-*.jsonl");
                watcher.IncludeSubdirectories = true;
                watcher.NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size;
                watcher.Created += OnFileChanged;
                watcher.Changed += OnFileChanged;
                watcher.Deleted += OnFileChanged;
                watcher.Renamed += OnFileRenamed;
                watcher.Error += delegate { lock (pendingLock) { nextScan = DateTime.MinValue; } };
                watcher.EnableRaisingEvents = true;
                lock (pendingLock) { nextScan = DateTime.MinValue; }
            }

            string[] changed;
            bool scan;
            lock (pendingLock)
            {
                changed = new List<string>(pending).ToArray();
                pending.Clear();
                scan = now >= nextScan;
                if (scan) nextScan = now.AddSeconds(15);
            }

            DateTime cutoff = now - StaleAfter;
            if (now >= nextIndexRead)
            {
                nextIndexRead = now.AddMilliseconds(600);
                if (File.Exists(database) && HistoryIndex.TryRead(database, locks, cutoff, indexedActivity))
                    lastIndexRead = now;
                else if (now - lastIndexRead > TimeSpan.FromSeconds(5))
                    indexedActivity.Clear();
            }
            if (scan && Directory.Exists(sessions))
            {
                foreach (string path in Directory.EnumerateFiles(sessions, "rollout-*.jsonl", SearchOption.AllDirectories))
                {
                    if (File.GetLastWriteTimeUtc(path) >= cutoff) Refresh(path);
                }
            }

            foreach (string path in changed) Refresh(path);

            var active = new HashSet<string>(indexedActivity, StringComparer.OrdinalIgnoreCase);
            var expired = new List<string>();
            foreach (var entry in rollouts)
            {
                if (entry.Value.LastWrite < cutoff) expired.Add(entry.Key);
                else if (entry.Value.Active) active.Add(RolloutThread(entry.Key));
            }
            foreach (string path in expired) rollouts.Remove(path);
            activeCount = active.Count;
        }

        private static string RolloutThread(string path)
        {
            string name = Path.GetFileNameWithoutExtension(path);
            Guid thread;
            if (name.Length >= 36 && Guid.TryParseExact(name.Substring(name.Length - 36), "D", out thread))
                return thread.ToString("D");
            return path;
        }

        private void Refresh(string path)
        {
            Rollout rollout;
            if (!rollouts.TryGetValue(path, out rollout)) rollout = new Rollout();
            try
            {
                rollout.Read(path);
                rollouts[path] = rollout;
            }
            catch (FileNotFoundException) { rollouts.Remove(path); }
            catch (DirectoryNotFoundException) { rollouts.Remove(path); }
            catch (IOException) { lock (pendingLock) { pending.Add(path); } }
            catch (UnauthorizedAccessException) { }
        }

        private void OnFileChanged(object sender, FileSystemEventArgs args)
        {
            lock (pendingLock) { pending.Add(args.FullPath); }
        }

        private void OnFileRenamed(object sender, RenamedEventArgs args)
        {
            lock (pendingLock)
            {
                if (args.OldName.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) pending.Add(args.OldFullPath);
                if (args.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) pending.Add(args.FullPath);
            }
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
                if (watcher != null) watcher.Dispose();
            }
        }
    }

    internal sealed class Rollout
    {
        private const int MaxLineBytes = 1024 * 1024;
        private static readonly byte[] EventType = Encoding.ASCII.GetBytes("\"event_msg\"");
        private readonly JavaScriptSerializer json = new JavaScriptSerializer();
        private readonly byte[] buffer = new byte[32768];
        private long offset;
        private long observedLength;
        private DateTime creation;
        private string activeTurn;

        internal bool Active { get { return activeTurn != null; } }
        internal DateTime LastWrite { get; private set; }

        internal void Read(string path)
        {
            var info = new FileInfo(path);
            DateTime write = info.LastWriteTimeUtc;
            using (var file = new FileStream(path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, buffer.Length, FileOptions.SequentialScan))
            {
                long length = file.Length;
                if (creation != info.CreationTimeUtc || length < observedLength || write < LastWrite)
                {
                    creation = info.CreationTimeUtc;
                    offset = 0;
                    observedLength = 0;
                    activeTurn = null;
                }
                if (length > offset && (length != observedLength || write != LastWrite))
                    ReadAppended(file, length);
                observedLength = length;
                LastWrite = write;
            }
        }

        private void ReadAppended(FileStream file, long length)
        {
            long position = offset;
            file.Position = position;
            using (var line = new MemoryStream())
            {
                bool oversized = false;
                while (position < length)
                {
                    int count = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - position));
                    if (count == 0) break;
                    int start = 0;
                    while (start < count)
                    {
                        int newline = Array.IndexOf(buffer, (byte)'\n', start, count - start);
                        int end = newline < 0 ? count : newline;
                        int size = end - start;
                        oversized = oversized || line.Length + size > MaxLineBytes;
                        if (!oversized) line.Write(buffer, start, size);
                        if (newline >= 0)
                        {
                            if (!oversized) ApplyLine(line.GetBuffer(), (int)line.Length);
                            line.SetLength(0);
                            oversized = false;
                            offset = position + newline + 1;
                        }
                        start = end + 1;
                    }
                    position += count;
                }
            }
        }

        private void ApplyLine(byte[] bytes, int length)
        {
            // Rollout envelopes put the record type before the payload. Inspect candidate records only.
            int end = Math.Min(length, 256) - EventType.Length;
            int index = 0;
            for (; index <= end; index++)
            {
                int match = 0;
                while (match < EventType.Length && bytes[index + match] == EventType[match]) match++;
                if (match == EventType.Length) break;
            }
            if (index > end) return;

            string line = Encoding.UTF8.GetString(bytes, 0, length);
            if (line.IndexOf("\"task_started\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"task_complete\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"turn_started\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"turn_completed\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"turn_complete\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"turn_aborted\"", StringComparison.Ordinal) < 0 &&
                line.IndexOf("\"turn_failed\"", StringComparison.Ordinal) < 0) return;

            Dictionary<string, object> record;
            try { record = json.Deserialize<Dictionary<string, object>>(line.TrimStart('\uFEFF')); }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }

            object payload;
            if (record == null || GetString(record, "type") != "event_msg" ||
                !record.TryGetValue("payload", out payload)) return;
            var message = payload as Dictionary<string, object>;
            if (message == null) return;
            string turnId = GetString(message, "turn_id");
            switch (GetString(message, "type"))
            {
                case "task_started":
                case "turn_started":
                    activeTurn = turnId ?? String.Empty;
                    break;
                case "task_complete":
                case "turn_complete":
                case "turn_completed":
                case "turn_aborted":
                case "turn_failed":
                    if (turnId == null || activeTurn == String.Empty || activeTurn == turnId) activeTurn = null;
                    break;
            }
        }

        private static string GetString(Dictionary<string, object> values, string key)
        {
            object value;
            return values.TryGetValue(key, out value) ? value as string : null;
        }
    }
}
