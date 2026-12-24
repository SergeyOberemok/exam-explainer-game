using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace ExamCards.UI.Tests
{
    /// <summary>The module every feature is built on.</summary>
    public class CommonTests
    {
        SynchronizationContext _savedContext;

        // Without the Editor's context a completed task's continuation runs at once, so nothing here waits.
        [SetUp]
        public void SetUp()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
        }

        [TearDown]
        public void TearDown() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        [Test]
        public void RequestScope_PassesTheResultOn()
        {
            var scope = new RequestScope();
            var result = 0;
            scope.Run(_ => Task.FromResult(7), value => result = value, _ => Assert.Fail("It didn't fail."));
            Assert.AreEqual(7, result);
            Assert.IsTrue(scope.IsActive);
        }

        [Test]
        public void RequestScope_AnotherRequest_DropsTheOneRunning()
        {
            var scope = new RequestScope();
            var slow = new TaskCompletionSource<int>();
            var results = new List<int>();
            var slowToken = CancellationToken.None;
            scope.Run(token => { slowToken = token; return slow.Task; }, results.Add, _ => Assert.Fail("It didn't fail."));
            scope.Run(_ => Task.FromResult(2), results.Add, _ => Assert.Fail("It didn't fail."));
            slow.SetResult(1);
            Assert.IsTrue(slowToken.IsCancellationRequested);
            CollectionAssert.AreEqual(new[] { 2 }, results);
        }

        [Test]
        public void RequestScope_AFailure_IsLoggedAndReported_AlsoWhenThrownBeforeTheFirstAwait()
        {
            var scope = new RequestScope();
            Exception failure = null;
            LogAssert.Expect(LogType.Exception, new Regex("no server"));
            scope.Run<int>(_ => throw new InvalidOperationException("no server"), _ => Assert.Fail("It failed."),
                e => failure = e);
            Assert.AreEqual("no server", failure?.Message);
        }

        [Test]
        public void RequestScope_AFailureAfterCancel_IsSilent()
        {
            var scope = new RequestScope();
            var request = new TaskCompletionSource<int>();
            scope.Run(_ => request.Task, _ => Assert.Fail("Cancelled."), _ => Assert.Fail("Cancelled."));
            scope.Cancel();
            request.SetException(new InvalidOperationException("late"));
            Assert.IsFalse(scope.IsActive);
        }

        sealed class Modal : IModal
        {
            public bool IsOpen { get; set; }
            public int KeyFrames { get; private set; }
            public void HandleKeys() => KeyFrames++;
            public void Close() => IsOpen = false;
        }

        [Test]
        public void ModalStack_OnlyTheFirstOpenModal_GetsTheKeys()
        {
            var stack = new ModalStack();
            var closed = new Modal();
            var top = new Modal { IsOpen = true };
            var under = new Modal { IsOpen = true };
            foreach (var modal in new[] { closed, top, under })
                stack.Add(modal);

            Assert.IsTrue(stack.HandleKeys());
            Assert.AreEqual((0, 1, 0), (closed.KeyFrames, top.KeyFrames, under.KeyFrames));

            stack.CloseAll(under);
            Assert.IsTrue(under.IsOpen);
            Assert.IsFalse(top.IsOpen);
            stack.CloseAll();
            Assert.IsFalse(stack.IsAnyOpen);
            Assert.IsFalse(stack.HandleKeys());
        }

        [Test]
        public void Subscriptions_UndoTheLatestFirst_AndOnlyOnce()
        {
            var order = new List<int>();
            var subscriptions = new Subscriptions();
            subscriptions.Add(() => order.Add(1));
            subscriptions.Add(() => order.Add(2));
            subscriptions.Dispose();
            subscriptions.Dispose();
            CollectionAssert.AreEqual(new[] { 2, 1 }, order);
        }

        [Test]
        public void ChipGroup_MarksOnlyTheChosenChip()
        {
            var row = new VisualElement();
            var chips = new ChipGroup<bool>(row, "test-chip", _ => { }, (false, "All"), (true, "New only"));
            chips.Select(true);
            Assert.IsFalse(row[0].ClassListContains("chip--sand"));
            Assert.IsTrue(row[1].ClassListContains("chip--sand"));
            Assert.AreEqual("NEW ONLY", row[1].Q<Label>().text);
        }

        [Test]
        public void Labels_NeverReadExamTextAsRichText() =>
            Assert.IsFalse(UiElements.Text("<b>literal</b>", "any").enableRichText);
    }
}
