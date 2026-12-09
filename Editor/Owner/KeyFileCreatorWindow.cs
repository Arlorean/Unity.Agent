using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace UnityAgent
{
    /// <summary>Owner tool: wraps the API key in a passphrase-protected .aikey file for sending once.</summary>
    public class KeyFileCreatorWindow : EditorWindow
    {
        string m_Key = "";
        string m_Pass1 = "";
        string m_Pass2 = "";
        bool m_UseStoredKey;
        bool m_Busy;
        string m_Status = "";
        MessageType m_StatusType = MessageType.None;

        [MenuItem(AssistantPaths.MenuRoot + "Create Encrypted Key File", priority = 101)]
        public static void Open()
        {
            var w = GetWindow<KeyFileCreatorWindow>(true, "Create Encrypted Key File");
            w.minSize = new Vector2(460, 330);
        }

        void OnDisable()
        {
            m_Key = m_Pass1 = m_Pass2 = "";
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Make a key file you can send to a teammate. They import it in the assistant window and type the passphrase.", EditorStyles.wordWrappedLabel);
            EditorGUILayout.Space();

            using (new EditorGUI.DisabledScope(m_Busy))
            {
                bool hasStored = WindowsCredentialStore.HasKey;
                using (new EditorGUI.DisabledScope(!hasStored))
                    m_UseStoredKey = EditorGUILayout.ToggleLeft("Use the key already saved on this computer", m_UseStoredKey && hasStored);
                if (!m_UseStoredKey)
                    m_Key = EditorGUILayout.PasswordField("API key", m_Key);

                EditorGUILayout.Space();
                m_Pass1 = EditorGUILayout.PasswordField("Passphrase", m_Pass1);
                m_Pass2 = EditorGUILayout.PasswordField("Passphrase again", m_Pass2);
                EditorGUILayout.LabelField($"At least {KeyFileCrypto.MinPassphraseLength} characters. A few unrelated words works well.", EditorStyles.miniLabel);

                EditorGUILayout.Space();
                if (GUILayout.Button(m_Busy ? "Encrypting…" : "Save key file…", GUILayout.Height(26)))
                    _ = Create();
            }

            if (!string.IsNullOrEmpty(m_Status)) EditorGUILayout.HelpBox(m_Status, m_StatusType);
            EditorGUILayout.Space();
            EditorGUILayout.HelpBox("Send the file by Slack and tell them the passphrase by phone or in person. Delete the Slack message after import.", MessageType.Info);
        }

        void SetStatus(string text, MessageType type)
        {
            m_Status = text;
            m_StatusType = type;
            Repaint();
        }

        async Task Create()
        {
            string key;
            if (m_UseStoredKey)
            {
                if (!WindowsCredentialStore.TryGet(out key)) { SetStatus("No key is saved on this computer.", MessageType.Error); return; }
            }
            else key = (m_Key ?? "").Trim();

            if (string.IsNullOrEmpty(key)) { SetStatus("Enter the API key.", MessageType.Error); return; }
            if (m_Pass1.Length < KeyFileCrypto.MinPassphraseLength) { SetStatus($"The passphrase must be at least {KeyFileCrypto.MinPassphraseLength} characters.", MessageType.Error); return; }
            if (m_Pass1 != m_Pass2) { SetStatus("The two passphrases don't match.", MessageType.Error); return; }

            var defaultDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            var path = EditorUtility.SaveFilePanel("Save key file", defaultDir, "studio-ai-key", KeyFileCrypto.Extension);
            if (string.IsNullOrEmpty(path)) return;

            if (IsInside(path, AssistantPaths.ProjectRoot))
            {
                SetStatus("Please save the key file outside the project folder, so it can never be committed.", MessageType.Error);
                return;
            }

            var pass = m_Pass1;
            m_Key = m_Pass1 = m_Pass2 = "";
            GUI.FocusControl(null);
            m_Busy = true;
            SetStatus("Encrypting…", MessageType.None);
            try
            {
                var envelope = await Task.Run(() => KeyFileCrypto.Encrypt(key, pass));
                File.WriteAllText(path, envelope, new UTF8Encoding(false));
                AssistantLog.Info("Created key file " + path);
                SetStatus("Saved " + Path.GetFileName(path) + ".", MessageType.Info);
                EditorUtility.RevealInFinder(path);
            }
            catch (Exception ex)
            {
                AssistantLog.Error("Key file creation failed", ex);
                SetStatus("Couldn't create the key file: " + ex.Message, MessageType.Error);
            }
            finally
            {
                key = pass = null;
                m_Busy = false;
                Repaint();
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
