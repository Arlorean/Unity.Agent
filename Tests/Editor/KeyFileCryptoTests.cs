using System;
using NUnit.Framework;

namespace UnityAgent.Tests
{
    public class KeyFileCryptoTests
    {
        const string FakeKey = "sk-ant-api03-TESTKEY_not-a-real-key-0123456789";
        const string Passphrase = "correct horse battery staple";
        const int FastIterations = KeyFileCrypto.MinIterations; // keep tests quick

        [Test]
        public void RoundTrip_ReturnsOriginalKey()
        {
            var env = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            Assert.AreEqual(FakeKey, KeyFileCrypto.Decrypt(env, Passphrase));
        }

        [Test]
        public void Envelope_HasExpectedFields_AndNoPlaintext()
        {
            var env = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            StringAssert.DoesNotContain("sk-ant", env);
            var root = Json.Parse(env);
            Assert.AreEqual(1, Json.Num(root, "v"));
            Assert.AreEqual("PBKDF2-SHA256", Json.Str(root, "kdf"));
            Assert.AreEqual(FastIterations, Json.Num(root, "iter"));
            foreach (var f in new[] { "salt", "iv", "ct", "mac" })
                Assert.IsNotEmpty(Json.Str(root, f), f);
        }

        [Test]
        public void DefaultIterations_Is600k()
        {
            Assert.AreEqual(600000, KeyFileCrypto.DefaultIterations);
        }

        [Test]
        public void WrongPassphrase_Throws()
        {
            var env = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            Assert.Throws<KeyFileCrypto.WrongPassphraseException>(() => KeyFileCrypto.Decrypt(env, "wrong passphrase!!"));
        }

        [Test]
        public void TamperedCiphertext_Throws()
        {
            var env = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            var root = (System.Collections.Generic.Dictionary<string, object>)Json.Parse(env);
            var ct = Convert.FromBase64String((string)root["ct"]);
            ct[0] ^= 0xFF;
            root["ct"] = Convert.ToBase64String(ct);
            Assert.Throws<KeyFileCrypto.WrongPassphraseException>(() => KeyFileCrypto.Decrypt(Json.Serialize(root), Passphrase));
        }

        [Test]
        public void TamperedIterations_Throws()
        {
            var env = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            var root = (System.Collections.Generic.Dictionary<string, object>)Json.Parse(env);
            root["iter"] = (double)(FastIterations + 1);
            Assert.Throws<KeyFileCrypto.WrongPassphraseException>(() => KeyFileCrypto.Decrypt(Json.Serialize(root), Passphrase));
        }

        [Test]
        public void Garbage_ThrowsFormatException()
        {
            Assert.Throws<FormatException>(() => KeyFileCrypto.Decrypt("not json", Passphrase));
            Assert.Throws<FormatException>(() => KeyFileCrypto.Decrypt("{\"v\":2}", Passphrase));
        }

        [Test]
        public void SameInput_ProducesDifferentCiphertext()
        {
            var a = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            var b = KeyFileCrypto.Encrypt(FakeKey, Passphrase, FastIterations);
            Assert.AreNotEqual(a, b);
        }

        [Test]
        public void FixedTimeEquals_Works()
        {
            Assert.IsTrue(KeyFileCrypto.FixedTimeEquals(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 3 }));
            Assert.IsFalse(KeyFileCrypto.FixedTimeEquals(new byte[] { 1, 2, 3 }, new byte[] { 1, 2, 4 }));
            Assert.IsFalse(KeyFileCrypto.FixedTimeEquals(new byte[] { 1, 2 }, new byte[] { 1, 2, 3 }));
        }
    }
}
