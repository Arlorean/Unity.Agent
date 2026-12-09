using System;
using System.IO;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>First-run key entry: paste the key, or import an encrypted .aikey file with its passphrase.</summary>
    public class KeySetupView : VisualElement
    {
        readonly TextField m_KeyField;
        readonly TextField m_PassField;
        readonly Label m_FileLabel;
        readonly VisualElement m_PassRow;
        readonly Label m_Status;
        readonly Button m_SaveKey;
        readonly Button m_Unlock;
        readonly Button m_Import;
        string m_FilePath;
        bool m_Busy;

        public event Action Completed;

        public KeySetupView()
        {
            AddToClassList("ua-key-setup");

            var title = new Label("Set up the AI key (one time)");
            title.AddToClassList("ua-title");
            Add(title);

            var intro = new Label("This computer needs the studio's AI key before the assistant can answer. " +
                                  "If you don't have it, ask " + AssistantPaths.SupportContact + ". " +
                                  "The key is kept safely in Windows Credential Manager, not in the project.");
            intro.AddToClassList("ua-muted");
            Add(intro);

            // Option 1: paste.
            var pasteBox = Section("Paste the key");
            m_KeyField = new TextField { isPasswordField = true, maskChar = '•' };
            m_KeyField.AddToClassList("ua-key-field");
            m_KeyField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == UnityEngine.KeyCode.Return || e.keyCode == UnityEngine.KeyCode.KeypadEnter) SavePasted();
            });
            pasteBox.Add(m_KeyField);
            m_SaveKey = new Button(SavePasted) { text = "Save key" };
            m_SaveKey.AddToClassList("ua-primary");
            pasteBox.Add(m_SaveKey);
            Add(pasteBox);

            var or = new Label("or");
            or.AddToClassList("ua-or");
            Add(or);

            // Option 2: key file.
            var fileBox = Section("Import a key file");
            m_Import = new Button(PickFile) { text = "Import key file…" };
            fileBox.Add(m_Import);
            m_FileLabel = new Label();
            m_FileLabel.AddToClassList("ua-muted");
            fileBox.Add(m_FileLabel);
            m_PassRow = new VisualElement();
            m_PassRow.Add(new Label("Passphrase (" + AssistantPaths.SupportContact + " will tell you)"));
            m_PassField = new TextField { isPasswordField = true, maskChar = '•' };
            m_PassField.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode == UnityEngine.KeyCode.Return || e.keyCode == UnityEngine.KeyCode.KeypadEnter) UnlockFile();
            });
            m_PassRow.Add(m_PassField);
            m_Unlock = new Button(UnlockFile) { text = "Unlock and save" };
            m_Unlock.AddToClassList("ua-primary");
            m_PassRow.Add(m_Unlock);
            m_PassRow.style.display = DisplayStyle.None;
            fileBox.Add(m_PassRow);
            Add(fileBox);

            m_Status = new Label();
            m_Status.AddToClassList("ua-status");
            Add(m_Status);

#if !UNITY_EDITOR_WIN
            SetEnabled(false);
            m_Status.text = "Windows only for now.";
#endif
        }

        static VisualElement Section(string heading)
        {
            var box = new VisualElement();
            box.AddToClassList("ua-box");
            var h = new Label(heading);
            h.AddToClassList("ua-box-heading");
            box.Add(h);
            return box;
        }

        void SetBusy(bool busy, string status)
        {
            m_Busy = busy;
            m_SaveKey.SetEnabled(!busy);
            m_Unlock.SetEnabled(!busy);
            m_Import.SetEnabled(!busy);
            m_Status.text = status ?? "";
            m_Status.RemoveFromClassList("ua-status-error");
        }

        void ShowError(string message)
        {
            SetBusy(false, message);
            m_Status.AddToClassList("ua-status-error");
        }

        void SavePasted()
        {
            if (m_Busy) return;
            var key = (m_KeyField.value ?? "").Trim();
            m_KeyField.value = ""; // clear immediately
            if (key.Length == 0) { ShowError("Please paste a key first."); return; }
            _ = ValidateAndStore(key);
        }

        void PickFile()
        {
            var path = EditorUtility.OpenFilePanel("Choose the key file", Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads", KeyFileCrypto.Extension);
            if (string.IsNullOrEmpty(path)) return;
            m_FilePath = path;
            m_FileLabel.text = "Key file: " + Path.GetFileName(path);
            m_PassRow.style.display = DisplayStyle.Flex;
            m_PassField.Focus();
        }

        void UnlockFile()
        {
            if (m_Busy || string.IsNullOrEmpty(m_FilePath)) return;
            var pass = m_PassField.value ?? "";
            m_PassField.value = ""; // clear immediately
            if (pass.Length == 0) { ShowError("Please type the passphrase."); return; }
            _ = DecryptThenStore(m_FilePath, pass);
        }

        async Task DecryptThenStore(string path, string passphrase)
        {
            SetBusy(true, "Unlocking the key file…");
            string key;
            try
            {
                // PBKDF2 with 600k iterations takes a moment; keep it off the main thread.
                key = await Task.Run(() => KeyFileCrypto.DecryptFile(path, passphrase));
            }
            catch (KeyFileCrypto.WrongPassphraseException)
            {
                ShowError("That passphrase didn't work. Check it with " + AssistantPaths.SupportContact + " and try again.");
                return;
            }
            catch (Exception ex)
            {
                AssistantLog.Warn("Key file import failed: " + ex.Message);
                ShowError(ex is FormatException ? ex.Message : "Couldn't read that key file.");
                return;
            }
            finally
            {
                passphrase = null;
            }
            await ValidateAndStore(key);
        }

        async Task ValidateAndStore(string key)
        {
            SetBusy(true, "Checking the key…");
            KeyCheckResult result;
            try
            {
                result = await ApiKeyValidator.ValidateAsync(key);
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Key validation crashed", ex);
                ShowError("Couldn't check the key right now. Please try again.");
                return;
            }
            AssistantLog.Info("Key check: " + result.Outcome + " " + result.Details);

            if (result.Outcome != KeyCheck.Valid && result.Outcome != KeyCheck.NoCredit)
            {
                ShowError(result.Message);
                return;
            }
            try
            {
                WindowsCredentialStore.Set(key);
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Couldn't store key", ex);
                ShowError("Couldn't save the key on this computer. Please tell " + AssistantPaths.SupportContact + ".");
                return;
            }
            finally
            {
                key = null;
            }
            AssistantSession.KeyRejected = false;
            AssistantLog.Info("API key saved to Windows Credential Manager.");
            SetBusy(false, result.Outcome == KeyCheck.NoCredit ? result.Message : "Key saved.");
            Completed?.Invoke();
        }
    }
}
