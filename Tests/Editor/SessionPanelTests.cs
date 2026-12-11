using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace UnityAgent.Tests
{
    public class SessionPanelTests
    {
        const string DoItClass = "ua-doit";
        const double RedrawTimeoutSeconds = 5;

        sealed class HostWindow : EditorWindow { }

        string m_Root;
        HostWindow m_First, m_Second;

        [SetUp]
        public void SetUp()
        {
            m_Root = Path.Combine(Path.GetTempPath(), "UnityAgentTests-" + System.Guid.NewGuid().ToString("N"));
            SessionStore.RootOverride = m_Root;
            m_First = ShowHost();
            m_Second = ShowHost();
        }

        [TearDown]
        public void TearDown()
        {
            m_First.Close();
            m_Second.Close();
            SessionStore.RootOverride = null;
            if (Directory.Exists(m_Root)) Directory.Delete(m_Root, true);
        }

        /// <summary>Docking or maximizing a window moves its content to another UI Toolkit panel.</summary>
        [UnityTest]
        public IEnumerator SessionChange_IsDrawnAfterMovingToAnotherPanel()
        {
            var (panel, session) = ShowDraftIn(m_First);
            m_Second.rootVisualElement.Add(panel);

            SessionRunner.ChangeSettings(session, SessionSchema.ModeDoIt, null, null);

            yield return WaitForDoIt(panel);
            Assert.IsTrue(panel.ClassListContains(DoItClass), "the panel stopped listening when it moved");
        }

        [UnityTest]
        public IEnumerator SessionChange_WhileDetached_IsDrawnOnReattach()
        {
            var (panel, session) = ShowDraftIn(m_First);
            panel.RemoveFromHierarchy();

            SessionRunner.ChangeSettings(session, SessionSchema.ModeDoIt, null, null);
            m_Second.rootVisualElement.Add(panel);

            yield return WaitForDoIt(panel);
            Assert.IsTrue(panel.ClassListContains(DoItClass), "the panel missed a change made while it was detached");
        }

        static HostWindow ShowHost()
        {
            var window = ScriptableObject.CreateInstance<HostWindow>();
            window.ShowUtility();
            return window;
        }

        static (SessionPanel panel, SessionRecord session) ShowDraftIn(EditorWindow window)
        {
            var panel = new SessionPanel();
            window.rootVisualElement.Add(panel);
            var session = SessionCatalog.CreateDraft("");
            panel.ShowSession(session, null);
            Assert.IsFalse(panel.ClassListContains(DoItClass));
            return (panel, session);
        }

        static IEnumerator WaitForDoIt(SessionPanel panel)
        {
            var deadline = EditorApplication.timeSinceStartup + RedrawTimeoutSeconds;
            while (!panel.ClassListContains(DoItClass) && EditorApplication.timeSinceStartup < deadline) yield return null;
        }
    }
}
