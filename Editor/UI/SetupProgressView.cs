using UnityEditor;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>"Setting up AI tools (one-time)…" with one friendly line per step.</summary>
    public class SetupProgressView : VisualElement
    {
        static readonly string[] s_Spinner = { "◐", "◓", "◑", "◒" };
        readonly VisualElement m_List;
        readonly VisualElement m_FailureBox;
        int m_Frame;

        public SetupProgressView()
        {
            AddToClassList("ua-setup");
            var title = new Label("Setting up AI tools (one-time)…");
            title.AddToClassList("ua-title");
            Add(title);
            var sub = new Label("This happens in the background. You can keep working in Unity.");
            sub.AddToClassList("ua-muted");
            Add(sub);

            m_List = new VisualElement();
            m_List.AddToClassList("ua-setup-list");
            Add(m_List);

            m_FailureBox = new VisualElement();
            m_FailureBox.AddToClassList("ua-error-box");
            m_FailureBox.Add(new Label("AI tools couldn't be set up on this computer. Please tell " + AssistantPaths.SupportContact + "."));
            var copy = new Button(() => EditorGUIUtility.systemCopyBuffer = BootstrapState.DetailsText()) { text = "Copy details" };
            m_FailureBox.Add(copy);
            Add(m_FailureBox);

            schedule.Execute(() => { m_Frame++; Refresh(); }).Every(200);
            Refresh();
        }

        public void Refresh()
        {
            m_List.Clear();
            bool failed = false;
            foreach (var s in BootstrapState.Steps)
            {
                if (s.id == ProjectCheckStep.StepId) continue; // owner-only, shown as a banner instead
                string icon, text = s.friendlyName;
                switch (s.status)
                {
                    case StepStatus.Ready: icon = "✓"; break;
                    case StepStatus.Failed: icon = "✗"; failed = true; break;
                    case StepStatus.NeedsUser: icon = "•"; text = s.message; break;
                    case StepStatus.NotChecked: icon = "…"; break;
                    default: icon = s_Spinner[m_Frame % s_Spinner.Length]; break;
                }
                var row = new VisualElement();
                row.AddToClassList("ua-setup-row");
                var i = new Label(icon);
                i.AddToClassList("ua-setup-icon");
                row.Add(i);
                row.Add(new Label(text));
                m_List.Add(row);
            }
            if (BootstrapState.Steps.Count == 0)
                m_List.Add(new Label(s_Spinner[m_Frame % s_Spinner.Length] + "  Getting started…"));
            m_FailureBox.style.display = failed ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
}
