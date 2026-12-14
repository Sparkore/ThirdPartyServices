namespace ServiceImplementation.FirebaseServices.Tests
{
    using NUnit.Framework;
    using UnityEngine;

    public class CrashlyticsLogFilterTests
    {
        private static CrashlyticsLogFilter Filter(CrashlyticsLogLevel level = CrashlyticsLogLevel.All, bool errors = true, int max = 30) =>
            new(new CrashlyticsLogSettings(level, errors, max));

        [TestCase(CrashlyticsLogLevel.All, LogType.Log, true)]
        [TestCase(CrashlyticsLogLevel.Warning, LogType.Log, false)]
        [TestCase(CrashlyticsLogLevel.Warning, LogType.Warning, true)]
        [TestCase(CrashlyticsLogLevel.Warning, LogType.Exception, true)]
        [TestCase(CrashlyticsLogLevel.Error, LogType.Warning, false)]
        [TestCase(CrashlyticsLogLevel.Error, LogType.Assert, true)]
        [TestCase(CrashlyticsLogLevel.Off, LogType.Exception, false)]
        public void Breadcrumbs_follow_the_level(CrashlyticsLogLevel level, LogType type, bool expected) =>
            Assert.AreEqual(expected, Filter(level).IsBreadcrumb(type));

        [Test]
        public void Main_thread_exceptions_are_left_to_the_sdk()
        {
            var filter = Filter();
            Assert.IsFalse(filter.TakeNonFatal(LogType.Exception, "boom", "at A", mainThread: true));
            Assert.IsTrue(filter.TakeNonFatal(LogType.Exception, "boom", "at A", mainThread: false));
        }

        [Test]
        public void Errors_are_sent_only_when_the_build_sends_them()
        {
            Assert.IsTrue(Filter(errors: true).TakeNonFatal(LogType.Error, "e", "at A", true));
            Assert.IsTrue(Filter(errors: true).TakeNonFatal(LogType.Assert, "e", "at A", true));
            Assert.IsFalse(Filter(errors: false).TakeNonFatal(LogType.Error, "e", "at A", true));
            Assert.IsFalse(Filter().TakeNonFatal(LogType.Warning, "w", "at A", true));
            Assert.IsFalse(Filter().TakeNonFatal(LogType.Log, "l", "at A", true));
        }

        [Test]
        public void The_same_error_is_sent_once_per_session()
        {
            var filter = Filter();
            Assert.IsTrue(filter.TakeNonFatal(LogType.Error, "e", "at A", true));
            Assert.IsFalse(filter.TakeNonFatal(LogType.Error, "e", "at A", true));
            Assert.IsTrue(filter.TakeNonFatal(LogType.Error, "e", "at B", true), "another stack is another error");
            Assert.AreEqual(2, filter.NonFatalCount);
        }

        [Test]
        public void A_session_sends_at_most_the_cap()
        {
            var filter = Filter(max: 3);
            for (var i = 0; i < 10; i++) filter.TakeNonFatal(LogType.Error, $"e{i}", "at A", true);
            Assert.AreEqual(3, filter.NonFatalCount);
        }

        [Test]
        public void A_logged_error_carries_the_unity_stack()
        {
            var e = new LoggedErrorException(LogType.Error, "msg", "Foo.Bar () (at Assets/Foo.cs:12)", mainThread: false);
            Assert.AreEqual("Foo.Bar () (at Assets/Foo.cs:12)", e.StackTrace);
            StringAssert.Contains("[worker thread] Error: msg", e.Message);
        }
    }
}
