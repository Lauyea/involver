using System;
using System.Collections.Generic;
using System.Threading.Tasks;

using DataAccess.Services.RoutineWork;

using NUnit.Framework;

namespace InvolverTest.Services
{
    /// <summary>
    /// 排程的步驟互相獨立，最後才讓整次執行標記為失敗
    /// </summary>
    [TestFixture]
    public class RoutineStepRunnerTests
    {
        [Test]
        public async Task RunAsync_WhenFirstStepFails_RunsTheRestAndThrowsAtTheEnd()
        {
            var recorded = new List<string>();
            var executed = new List<string>();
            var runner = new RoutineStepRunner("Work", (step, _) =>
            {
                recorded.Add(step);
                return Task.CompletedTask;
            });

            var first = await runner.RunAsync("first", _ => throw new InvalidOperationException("壞了"));
            var second = await runner.RunAsync("second", _ =>
            {
                executed.Add("second");
                return Task.CompletedTask;
            });
            runner.Skip("third");

            Assert.Multiple(() =>
            {
                Assert.That(first, Is.False);
                Assert.That(second, Is.True);
                Assert.That(executed, Is.EqualTo(new[] { "second" }));
                Assert.That(recorded, Is.EqualTo(new[] { "first" }));
                Assert.That(
                    Assert.Throws<InvalidOperationException>(runner.ThrowIfFailed)!.Message,
                    Is.EqualTo("Work failed steps: first, third (skipped)"));
            });
        }

        [Test]
        public async Task ThrowIfFailed_WhenEveryStepSucceeds_DoesNotThrow()
        {
            var runner = new RoutineStepRunner("Work", (_, _) => Task.CompletedTask);

            await runner.RunAsync("first", _ => Task.CompletedTask);

            Assert.DoesNotThrow(runner.ThrowIfFailed);
        }
    }
}
