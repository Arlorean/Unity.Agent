using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>Owner tool (UI Toolkit): wraps the API key in a passphrase-protected .aikey file for sending once.</summary>
    public class KeyFileCreatorWindow : EditorWindow
    {
        const string UssPath = "Packages/" + AssistantPaths.PackageName + "/Editor/UI/AssistantWindow.uss";

        Toggle m_UseStored;
        TextField m_Key, m_Pass1, m_Pass2;
        Button m_Save;
        HelpBox m_Status;
        bool m_Busy;

        [MenuItem(AssistantPaths.MenuRoot + "Create Encrypted Key File", priority = 101)]
        public static void Open()
        {
            var w = GetWindow<KeyFileCreatorWindow>(true, "Create Encrypted Key File");
            w.minSize = new Vector2(480, 340);
        }

        void OnDisable()
        {
            if (m_Key != null) m_Key.value = "";
            if (m_Pass1 != null) m_Pass1.value = "";
            if (m_Pass2 != null) m_Pass2.value = "";
        }

        public void CreateGUI()
        {
            var style = AssetDatabase.LoadAssetAtPath<StyleSheet>(UssPath);
            if (style != null) rootVisualElement.styleSheets.Add(style);
            var page = new VisualElement();
            page.AddToClassList("ua-settings-page");
            rootVisualElement.Add(page);

            page.Add(AgentPreferencesProvider.Note("Make a key file you can send to a teammate. They import it in the assistant window and type the passphrase."));

            m_UseStored = new Toggle { value = false };
            m_UseStored.SetEnabled(WindowsCredentialStore.HasKey);
            m_UseStored.RegisterValueChangedCallback(e => m_Key.parent.style.display = e.newValue ? DisplayStyle.None : DisplayStyle.Flex);
            page.Add(AgentPreferencesProvider.Row("Use the key saved here", "Use the key already saved on this computer instead of pasting one", m_UseStored));

            m_Key = Password();
            page.Add(AgentPreferencesProvider.Row("API key", "The Claude Console API key to put in the file", m_Key));
            m_Pass1 = Password();
            page.Add(AgentPreferencesProvider.Row("Passphrase", $"At least {KeyFileCrypto.MinPassphraseLength} characters. A few unrelated words works well.", m_Pass1));
            m_Pass2 = Password();
            page.Add(AgentPreferencesProvider.Row("Passphrase again", "Type the passphrase again to check it", m_Pass2));

            m_Save = new Button(() => _ = Create()) { text = "Save key file…", tooltip = "Choose where to save the .aikey file (outside the project)" };
            m_Save.AddToClassList("ua-primary");
            m_Save.AddToClassList("ua-settings-button");
            page.Add(m_Save);

            m_Status = new HelpBox("", HelpBoxMessageType.None);
            m_Status.style.display = DisplayStyle.None;
            page.Add(m_Status);
            page.Add(new HelpBox("Send the file by Slack and tell them the passphrase by phone or in person. Delete the Slack message after import.", HelpBoxMessageType.Info));
        }

        static TextField Password()
        {
            var f = new TextField { isPasswordField = true, maskChar = '•' };
            return f;
        }

        void SetStatus(string text, HelpBoxMessageType type)
        {
            m_Status.text = text;
            m_Status.messageType = type;
            m_Status.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
        }

        async Task Create()
        {
            if (m_Busy) return;
            string key;
            if (m_UseStored.value)
            {
                if (!WindowsCredentialStore.TryGet(out key)) { SetStatus("No key is saved on this computer.", HelpBoxMessageType.Error); return; }
            }
            else key = (m_Key.value ?? "").Trim();

            var pass = m_Pass1.value ?? "";
            if (string.IsNullOrEmpty(key)) { SetStatus("Enter the API key.", HelpBoxMessageType.Error); return; }
            if (pass.Length < KeyFileCrypto.MinPassphraseLength) { SetStatus($"The passphrase must be at least {KeyFileCrypto.MinPassphraseLength} characters.", HelpBoxMessageType.Error); return; }
            if (pass != m_Pass2.value) { SetStatus("The two passphrases don't match.", HelpBoxMessageType.Error); return; }

            var path = EditorUtility.SaveFilePanel("Save key file", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "studio-ai-key", KeyFileCrypto.Extension);
            if (string.IsNullOrEmpty(path)) return;
            if (IsInside(path, AssistantPaths.ProjectRoot))
            {
                SetStatus("Please save the key file outside the project folder, so it can never be committed.", HelpBoxMessageType.Error);
                return;
            }

            m_Key.value = m_Pass1.value = m_Pass2.value = "";
            m_Busy = true;
            m_Save.SetEnabled(false);
            SetStatus("Encrypting…", HelpBoxMessageType.None);
            try
            {
                var envelope = await Task.Run(() => KeyFileCrypto.Encrypt(key, pass));
                File.WriteAllText(path, envelope, new UTF8Encoding(false));
                AssistantLog.Info("Created key file " + path);
                SetStatus("Saved " + Path.GetFileName(path) + ".", HelpBoxMessageType.Info);
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Key file creation failed", ex);
                SetStatus("Couldn't create the key file: " + ex.Message, HelpBoxMessageType.Error);
            }
            finally
            {
                key = pass = null;
                m_Busy = false;
                m_Save.SetEnabled(true);
            }
        }

        public static bool IsInside(string path, string folder)
        {
            var full = Path.GetFullPath(path).TrimEnd('\\', '/') + "\\";
            var root = Path.GetFullPath(folder).TrimEnd('\\', '/') + "\\";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
        }
    }
}
