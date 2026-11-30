using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEngine;

namespace ExamCards.Exam.Tests
{
    public sealed class ApiEndpointStoreTests
    {
        string _backup;

        [SetUp]
        public void SetUp()
        {
            _backup = PlayerPrefs.GetString(ApiEndpointStore.PrefsKey, null);
            PlayerPrefs.DeleteKey(ApiEndpointStore.PrefsKey);
        }

        [TearDown]
        public void TearDown()
        {
            if (_backup == null)
                PlayerPrefs.DeleteKey(ApiEndpointStore.PrefsKey);
            else
                PlayerPrefs.SetString(ApiEndpointStore.PrefsKey, _backup);
        }

        [Test]
        public void ResolveFallsBackToTheDefault()
        {
            Assert.AreEqual("http://a:1", ApiEndpointStore.Resolve("http://a:1", null));
            Assert.IsNull(ApiEndpointStore.Saved);
        }

        [Test]
        public void SavedUrlWinsAndLosesItsTrailingSlash()
        {
            Assert.IsTrue(ApiEndpointStore.TrySave(" http://192.168.1.20:8000/ ", out _));
            Assert.AreEqual("http://192.168.1.20:8000", ApiEndpointStore.Saved);
            Assert.AreEqual("http://192.168.1.20:8000", ApiEndpointStore.Resolve("http://a:1", ApiEndpointStore.Saved));
        }

        [Test]
        public void InvalidUrlIsRejectedAndNotStored()
        {
            Assert.IsFalse(ApiEndpointStore.TrySave("not a url", out var error));
            Assert.IsNotEmpty(error);
            Assert.IsNull(ApiEndpointStore.Saved);
        }

        [Test]
        public void InvalidStoredValueIsIgnored()
        {
            PlayerPrefs.SetString(ApiEndpointStore.PrefsKey, "ftp://x");
            Assert.IsNull(ApiEndpointStore.Saved);
        }

        [Test]
        public void ResetRestoresTheDefault()
        {
            ApiEndpointStore.TrySave("https://example.com", out _);
            ApiEndpointStore.Reset();
            Assert.IsNull(ApiEndpointStore.Saved);
        }

        [TestCase("http://127.0.0.1:8000", true)]
        [TestCase("http://localhost:8000", true)]
        [TestCase("http://192.168.1.20:8000", false)]
        public void DetectsLoopback(string url, bool expected) =>
            Assert.AreEqual(expected, ApiEndpointStore.IsLoopback(url));
    }
}
