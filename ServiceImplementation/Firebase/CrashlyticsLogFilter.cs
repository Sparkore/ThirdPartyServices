namespace ServiceImplementation.FirebaseServices
{
    using System.Collections.Generic;
    using UnityEngine;

    /// <summary>Lowest Unity log type kept as a Crashlytics breadcrumb (the log lines shown with a report).</summary>
    public enum CrashlyticsLogLevel
    {
        /// <summary>No breadcrumbs.</summary>
        Off,
        /// <summary>Errors, asserts and exceptions.</summary>
        Error,
        /// <summary>Warnings and above.</summary>
        Warning,
        /// <summary>Every log, Debug.Log included.</summary>
        All,
    }

    /// <summary>What the Crashlytics reporter does with Unity logs in one kind of build (see <see cref="FirebaseConfig"/>).</summary>
    public readonly struct CrashlyticsLogSettings
    {
        public readonly CrashlyticsLogLevel Breadcrumbs;
        public readonly bool                ErrorsAsNonFatal;
        public readonly int                 MaxNonFatalsPerSession;

        public CrashlyticsLogSettings(CrashlyticsLogLevel breadcrumbs, bool errorsAsNonFatal, int maxNonFatalsPerSession)
        {
            this.Breadcrumbs            = breadcrumbs;
            this.ErrorsAsNonFatal       = errorsAsNonFatal;
            this.MaxNonFatalsPerSession = maxNonFatalsPerSession;
        }
    }

    /// <summary>
    /// Decides, for each Unity log, whether it becomes a Crashlytics breadcrumb and whether it is sent as a non-fatal report.
    /// No SDK calls, so it is tested in the editor. Thread-safe: logs arrive from job and DOTS worker threads too.
    /// </summary>
    public sealed class CrashlyticsLogFilter
    {
        private readonly CrashlyticsLogSettings settings;
        private readonly HashSet<int>           sent = new();
        private readonly object                 gate = new();
        private          int                    count;

        public CrashlyticsLogFilter(CrashlyticsLogSettings settings) { this.settings = settings; }

        /// <summary>Non-fatals sent this session.</summary>
        public int NonFatalCount { get { lock (this.gate) return this.count; } }

        public bool IsBreadcrumb(LogType type) => this.settings.Breadcrumbs switch
        {
            CrashlyticsLogLevel.All     => true,
            CrashlyticsLogLevel.Warning => type != LogType.Log,
            CrashlyticsLogLevel.Error   => type is LogType.Error or LogType.Assert or LogType.Exception,
            _                           => false,
        };

        /// <summary>
        /// True when this log should be sent as a non-fatal now. An exception on the main thread is left to the Crashlytics SDK,
        /// which reports it itself (sending it here too would count it twice); one from a worker thread the SDK never sees.
        /// Errors and asserts go only when the build sends them. The same message and stack go once per session, and at most
        /// <see cref="CrashlyticsLogSettings.MaxNonFatalsPerSession"/> in all, so a system that fails every frame cannot flood the quota.
        /// </summary>
        public bool TakeNonFatal(LogType type, string condition, string stackTrace, bool mainThread)
        {
            var wanted = type switch
            {
                LogType.Exception            => !mainThread,
                LogType.Error or LogType.Assert => this.settings.ErrorsAsNonFatal,
                _                            => false,
            };
            if (!wanted) return false;

            var key = Hash(condition, stackTrace);
            lock (this.gate)
            {
                if (this.count >= this.settings.MaxNonFatalsPerSession || !this.sent.Add(key)) return false;
                this.count++;
                return true;
            }
        }

        private static int Hash(string condition, string stackTrace)
        {
            unchecked
            {
                return ((condition ?? string.Empty).GetHashCode() * 397) ^ (stackTrace ?? string.Empty).GetHashCode();
            }
        }
    }
}
