namespace ServiceImplementation.FirebaseServices
{
    using System;
    using System.Collections.Generic;
    using System.Threading;
    using UnityEngine;
    using Zenject;

    /// <summary>
    /// Context attached to every crash and non-fatal report (Crashlytics custom keys): what the game was doing.
    /// Safe to call before Firebase has started and from any thread; values set early are sent once it starts.
    /// </summary>
    public interface ICrashContext
    {
        /// <summary>Sets a key shown with every later report. The same value twice is sent once.</summary>
        void Set(string key, string value);
    }

    /// <summary>
    /// Sends Unity logs to Firebase Crashlytics, filtered by <see cref="CrashlyticsLogFilter"/> with the settings of this kind of build
    /// (<see cref="FirebaseConfig"/>: debug builds with ENABLE_DEBUG, release builds without):
    /// breadcrumbs (<c>Crashlytics.Log</c>) for the log lines shown with a report, and non-fatal reports for errors and for exceptions
    /// thrown on worker threads (jobs, DOTS systems off the main thread). Main-thread exceptions and native crashes are reported by the SDK itself.
    /// Without the Crashlytics package (FIREBASE_CRASHLYTICS_EXISTS) every call does nothing.
    /// </summary>
    public sealed class CrashlyticsReporter : IInitializable, IDisposable, ICrashContext
    {
        // Crashlytics keeps 64 kB of log per session; one line is cut so a huge message cannot fill it alone.
        private const int MaxLine = 1024;

        private readonly IFirebaseAppService       firebase;
        private readonly FirebaseConfig            config;
        private readonly Dictionary<string, string> keys = new();
        private readonly object                    gate = new();

        private CrashlyticsLogFilter filter;
        private int                  mainThreadId;
        private volatile bool        ready;
        private bool                 disposed;

        public CrashlyticsReporter(IFirebaseAppService firebase, FirebaseConfig config)
        {
            this.firebase = firebase;
            this.config   = config;
        }

        /// <summary>The settings this build uses: the debug ones in builds with ENABLE_DEBUG, the release ones otherwise.</summary>
        public static CrashlyticsLogSettings SettingsFor(FirebaseConfig config)
        {
            if (config == null) return new CrashlyticsLogSettings(CrashlyticsLogLevel.Warning, false, 30);
#if ENABLE_DEBUG
            return config.DebugBuildLogs;
#else
            return config.ReleaseBuildLogs;
#endif
        }

        public async void Initialize()
        {
#if FIREBASE_CRASHLYTICS_EXISTS
            if (this.config != null && !this.config.UseCrashlytics) return;
            this.mainThreadId = Thread.CurrentThread.ManagedThreadId;
            this.filter       = new CrashlyticsLogFilter(SettingsFor(this.config));

            bool started;
            try { started = await this.firebase.WhenReady(); }
            catch (Exception e) { Debug.LogWarning($"[Crashlytics] Firebase did not start: {e.Message}"); return; }
            if (!started || this.disposed) return;

            global::Firebase.Crashlytics.Crashlytics.ReportUncaughtExceptionsAsFatal = this.config != null && this.config.UncaughtExceptionsAsFatal;
            lock (this.gate)
            {
                this.ready = true;
                foreach (var pair in this.keys) global::Firebase.Crashlytics.Crashlytics.SetCustomKey(pair.Key, pair.Value);
            }

            this.Set("debug_build", Debug.isDebugBuild ? "true" : "false");
            this.Set("unity_version", Application.unityVersion);
            Application.logMessageReceivedThreaded += this.OnLog;
#else
            await System.Threading.Tasks.Task.CompletedTask;
#endif
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            value ??= string.Empty;
            lock (this.gate)
            {
                if (this.keys.TryGetValue(key, out var old) && old == value) return;
                this.keys[key] = value;
#if FIREBASE_CRASHLYTICS_EXISTS
                if (this.ready) global::Firebase.Crashlytics.Crashlytics.SetCustomKey(key, value);
#endif
            }
        }

        public void Dispose()
        {
            this.disposed = true;
            Application.logMessageReceivedThreaded -= this.OnLog;
        }

#if FIREBASE_CRASHLYTICS_EXISTS
        private void OnLog(string condition, string stackTrace, LogType type)
        {
            try
            {
                if (this.filter.IsBreadcrumb(type)) global::Firebase.Crashlytics.Crashlytics.Log(Line(type, condition));

                var mainThread = Thread.CurrentThread.ManagedThreadId == this.mainThreadId;
                if (this.filter.TakeNonFatal(type, condition, stackTrace, mainThread))
                    global::Firebase.Crashlytics.Crashlytics.LogException(new LoggedErrorException(type, condition, stackTrace, mainThread));
            }
            catch
            {
                // A log handler must never throw: Unity would log that too, and call it again.
            }
        }
#else
        private void OnLog(string condition, string stackTrace, LogType type) { }
#endif

        private static string Line(LogType type, string condition)
        {
            var line = $"[{type}] {condition}";
            return line.Length > MaxLine ? line.Substring(0, MaxLine) : line;
        }
    }

    /// <summary>
    /// A Unity error log sent as a non-fatal report. It is never thrown: it carries the Unity log's own stack trace,
    /// so Crashlytics groups the reports by where the error was logged.
    /// </summary>
    public sealed class LoggedErrorException : Exception
    {
        private readonly string unityStackTrace;

        public LoggedErrorException(LogType type, string message, string unityStackTrace, bool mainThread)
            : base($"{(mainThread ? "" : "[worker thread] ")}{type}: {message}")
        {
            this.unityStackTrace = unityStackTrace ?? string.Empty;
        }

        public override string StackTrace => this.unityStackTrace;
    }
}
