using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using NUnit.Framework;

/// <summary>The console runner's counters, readable from the NUnit fixture (the other part of Program is
/// Core.Tests/Program.cs, compiled into this assembly as is).</summary>
public static partial class Program
{
    internal static int Checks { get { return _checks; } }
    internal static int Failures { get { return _failures; } }
}

namespace CivSim.Core.Tests.NUnit
{
    /// <summary>Each Test_* method of the console runner (Core.Tests/Program.cs) as its own NUnit test: it fails if
    /// any of that method's checks fail or it throws. Runs one at a time, since the checks share static counters.</summary>
    [TestFixture, NonParallelizable]
    public class CoreTests
    {
        /// <summary>The Test_* methods, in source order.</summary>
        public static IEnumerable<TestCaseData> Cases()
        {
            return typeof(Program).GetMethods(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
                .Where(m => m.Name.StartsWith("Test_") && m.GetParameters().Length == 0 && m.ReturnType == typeof(void))
                .OrderBy(m => m.MetadataToken)
                .Select(m => new TestCaseData(m).SetName(m.Name));
        }

        [TestCaseSource(nameof(Cases))]
        public void Run(MethodInfo test)
        {
            int checks = Program.Checks, failures = Program.Failures;
            try { test.Invoke(null, null); }
            catch (TargetInvocationException e) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); }
            int ran = Program.Checks - checks, failed = Program.Failures - failures;
            TestContext.Out.WriteLine(test.Name + ": " + ran + " checks, " + failed + " failed");
            Assert.That(failed, Is.EqualTo(0), failed + " of " + ran + " checks failed (see the FAIL lines in the output)");
        }

        [Test]
        public void FindsTheTests()
        {
            Assert.That(Cases().Count(), Is.GreaterThanOrEqualTo(48));
        }
    }
}
