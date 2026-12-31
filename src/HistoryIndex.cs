using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace AIAgentCapslockBlinker
{
    internal static class HistoryIndex
    {
#if PORTABLE
        private const string SqliteLibrary = "platform-sqlite";

        static HistoryIndex()
        {
            NativeLibrary.SetDllImportResolver(typeof(HistoryIndex).Assembly, (name, assembly, searchPath) =>
            {
                if (name != SqliteLibrary) return IntPtr.Zero;
                string library = OperatingSystem.IsMacOS() ? "/usr/lib/libsqlite3.dylib" : "libsqlite3.so.0";
                return NativeLibrary.Load(library, assembly, searchPath);
            });
        }
#else
        private const string SqliteLibrary = "winsqlite3.dll";
#endif
        private const int ReadOnly = 1;
        private const int Row = 100;
        private const int Done = 101;
        private const string ActiveTurns = @"
            SELECT current.thread_id, current.started_at
            FROM thread_turns AS current
            WHERE current.status = 'inProgress'
              AND NOT EXISTS (
                SELECT 1 FROM thread_turns AS newer
                WHERE newer.thread_id = current.thread_id
                  AND newer.rollout_ordinal > current.rollout_ordinal
              )";

        internal static bool TryRead(string database, string locks, DateTime cutoff, HashSet<string> active)
        {
            var snapshot = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long cutoffUnix = new DateTimeOffset(cutoff).ToUnixTimeSeconds();
            IntPtr connection = IntPtr.Zero;
            IntPtr statement = IntPtr.Zero;
            try
            {
                if (sqlite3_open_v2(Utf8(database), out connection, ReadOnly, IntPtr.Zero) != 0) return false;
                if (sqlite3_prepare_v2(connection, Utf8(ActiveTurns), -1, out statement, IntPtr.Zero) != 0) return false;

                int result;
                while ((result = sqlite3_step(statement)) == Row)
                {
                    string thread = Marshal.PtrToStringAnsi(sqlite3_column_text(statement, 0));
                    Guid id;
                    if (!Guid.TryParseExact(thread, "D", out id)) continue;
                    bool? writer = HasWriter(locks, thread);
                    if (writer ?? (sqlite3_column_int64(statement, 1) >= cutoffUnix)) snapshot.Add(thread);
                }
                if (result != Done) return false;

                active.Clear();
                active.UnionWith(snapshot);
                return true;
            }
            catch (DllNotFoundException) { return false; }
            catch (EntryPointNotFoundException) { return false; }
            finally
            {
                if (statement != IntPtr.Zero) sqlite3_finalize(statement);
                if (connection != IntPtr.Zero) sqlite3_close(connection);
            }
        }

        internal static bool? HasWriter(string locks, string thread)
        {
#if PORTABLE
            const int LockSharedNonBlocking = 1 | 4;
            string path = Path.Combine(locks, thread + ".lock");
            int descriptor = Open(path, 0);
            if (descriptor < 0) return null;
            try
            {
                if (Flock(descriptor, LockSharedNonBlocking) == 0) return false;
                return Marshal.GetLastPInvokeError() == (OperatingSystem.IsMacOS() ? 35 : 11) ? true : null;
            }
            finally { Close(descriptor); }
#else
            try
            {
                using (var file = new FileStream(Path.Combine(locks, thread + ".lock"), FileMode.Open,
                    FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    // Codex holds a whole-file lock. A read of the empty file succeeds only after release.
                    file.ReadByte();
                    return false;
                }
            }
            catch (IOException e)
            {
                int code = e.HResult & 0xFFFF;
                return code == 32 || code == 33 ? true : (bool?)null;
            }
            catch (UnauthorizedAccessException) { return null; }
#endif
        }

#if PORTABLE
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

        [DllImport("libc", EntryPoint = "flock", SetLastError = true)]
        private static extern int Flock(int descriptor, int operation);

        [DllImport("libc", EntryPoint = "close")]
        private static extern int Close(int descriptor);
#endif

        private static byte[] Utf8(string value) { return Encoding.UTF8.GetBytes(value + '\0'); }

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] name, out IntPtr db, int flags, IntPtr vfs);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr statement);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr statement, int column);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern long sqlite3_column_int64(IntPtr statement, int column);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr statement);

        [DllImport(SqliteLibrary, CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);
    }
}
