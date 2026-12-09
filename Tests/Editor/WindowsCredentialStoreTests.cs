using NUnit.Framework;

namespace UnityAgent.Tests
{
    [Category("Windows")]
    public class WindowsCredentialStoreTests
    {
        // Throwaway target so the real key is never touched.
        static readonly string Target = AssistantPaths.PackageName + "/unit-test-" + System.Guid.NewGuid().ToString("N");

        [TearDown]
        public void Cleanup()
        {
#if UNITY_EDITOR_WIN
            WindowsCredentialStore.Delete(Target);
#endif
        }

#if UNITY_EDITOR_WIN
        [Test]
        public void SetGetDelete_RoundTrip()
        {
            const string secret = "sk-ant-test-0000-not-real";
            Assert.IsFalse(WindowsCredentialStore.TryGet(Target, out _));
            WindowsCredentialStore.Set(Target, secret);
            Assert.IsTrue(WindowsCredentialStore.TryGet(Target, out var read));
            Assert.AreEqual(secret, read);
            WindowsCredentialStore.Set(Target, secret + "-2");
            Assert.IsTrue(WindowsCredentialStore.TryGet(Target, out read));
            Assert.AreEqual(secret + "-2", read);
            WindowsCredentialStore.Delete(Target);
            Assert.IsFalse(WindowsCredentialStore.TryGet(Target, out _));
        }

        [Test]
        public void Delete_Missing_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => WindowsCredentialStore.Delete(Target));
        }
#endif
    }
}
