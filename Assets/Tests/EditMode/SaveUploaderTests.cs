using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace ExamCards.Exam.Tests
{
    /// <summary>The board saves sent to the server: one at a time, only the latest per round, a drop winning.</summary>
    public class SaveUploaderTests
    {
        SynchronizationContext _savedContext;

        [SetUp]
        public void SetUp()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
        }

        [TearDown]
        public void TearDown() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        /// <summary>Holds each call until <see cref="Release"/>, so what waits meanwhile can be seen.</summary>
        sealed class Sync : IRoundSaveSync
        {
            public readonly List<string> Calls = new List<string>();
            TaskCompletionSource<bool> _gate;
            public bool Hold;
            public Exception Error;
            public bool CanSync = true;

            public bool CanSyncSaves => CanSync;

            public Task SaveAsync(string roundId, string progressJson, CancellationToken cancellationToken = default) =>
                Record("save " + roundId + " " + BoardProgressFrom(progressJson));

            public Task ForgetAsync(string roundId, CancellationToken cancellationToken = default) =>
                Record("forget " + roundId);

            public Task<IReadOnlyList<string>> LoadSavesAsync(CancellationToken cancellationToken = default) =>
                Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());

            Task Record(string call)
            {
                Calls.Add(call);
                if (Error != null)
                    return Task.FromException(Error);
                if (!Hold)
                    return Task.CompletedTask;
                _gate = new TaskCompletionSource<bool>();
                return _gate.Task;
            }

            public void Release() => _gate?.TrySetResult(true);

            static int BoardProgressFrom(string json) => JsonUtility.FromJson<BoardProgress>(json).elapsedSeconds;
        }

        static BoardProgress Progress(string roundId, int seconds) =>
            new BoardProgress { roundId = roundId, elapsedSeconds = seconds };

        [Test]
        public void SavesMadeWhileOneIsSent_SendOnlyTheLatestPerRound()
        {
            var sync = new Sync { Hold = true };
            var uploader = new SaveUploader(sync);

            uploader.Save(Progress("a", 1));
            uploader.Save(Progress("a", 2));
            uploader.Save(Progress("b", 1));
            uploader.Save(Progress("a", 3));
            sync.Hold = false;
            sync.Release();

            Assert.IsFalse(uploader.IsBusy);
            CollectionAssert.AreEqual(new[] { "save a 1", "save a 3", "save b 1" }, sync.Calls);
        }

        [Test]
        public void ADropWaiting_WinsOverTheRoundsPendingSave()
        {
            var sync = new Sync { Hold = true };
            var uploader = new SaveUploader(sync);

            uploader.Save(Progress("a", 1));
            uploader.Save(Progress("b", 1));
            uploader.Forget("b");
            sync.Hold = false;
            sync.Release();

            CollectionAssert.AreEqual(new[] { "save a 1", "forget b" }, sync.Calls);
        }

        [Test]
        public void AFailure_OnlyWarns_AndTheNextSaveIsSent()
        {
            var sync = new Sync { Error = new InvalidOperationException("offline") };
            var uploader = new SaveUploader(sync);
            LogAssert.Expect(LogType.Warning, new Regex("on the server"));

            uploader.Save(Progress("a", 1));
            sync.Error = null;
            uploader.Save(Progress("a", 2));

            CollectionAssert.AreEqual(new[] { "save a 1", "save a 2" }, sync.Calls);
        }

        [Test]
        public void WithoutAPlayerOrAServer_NothingIsSent()
        {
            var sync = new Sync { CanSync = false };
            new SaveUploader(sync).Save(Progress("a", 1));
            new SaveUploader(null).Forget("a");

            Assert.IsEmpty(sync.Calls);
        }
    }
}
