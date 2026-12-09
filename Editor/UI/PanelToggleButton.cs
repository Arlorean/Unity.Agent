using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>
    /// Icon button showing an arrow with a bar: "⇤" (arrow pointing left at a bar) when the session list is
    /// shown and pressing hides it; "⇥" mirrored the other way when it is hidden and pressing shows it.
    /// Drawn with vector paths so it is crisp at any scale.
    /// </summary>
    public class PanelToggleButton : Button
    {
        readonly VisualElement m_Glyph;
        bool m_PointLeft = true;

        public PanelToggleButton(Action onClick) : base(onClick)
        {
            AddToClassList("ua-icon-button");
            AddToClassList("ua-panel-toggle");
            m_Glyph = new VisualElement { pickingMode = PickingMode.Ignore };
            m_Glyph.AddToClassList("ua-panel-toggle-glyph");
            m_Glyph.generateVisualContent += Draw;
            Add(m_Glyph);
        }

        /// <summary>True: arrow points left (pressing hides the session list).</summary>
        public bool PointLeft
        {
            get => m_PointLeft;
            set
            {
                m_PointLeft = value;
                tooltip = value ? "Hide the session list" : "Show the session list";
                m_Glyph.MarkDirtyRepaint();
            }
        }

        void Draw(MeshGenerationContext ctx)
        {
            var r = m_Glyph.contentRect;
            if (r.width <= 0 || r.height <= 0) return;
            var p = ctx.painter2D;
            var color = resolvedStyle.color;
            if (color.a <= 0) color = EditorGUIUtility.isProSkin ? new Color(0.85f, 0.85f, 0.85f) : new Color(0.15f, 0.15f, 0.15f);
            p.strokeColor = color;
            p.lineWidth = 1.5f;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;

            float w = r.width, h = r.height;
            float pad = 2f, midY = h / 2f;
            // Bar on the side the arrow points to.
            float barX = m_PointLeft ? pad : w - pad;
            float tipX = m_PointLeft ? pad + 3f : w - pad - 3f;
            float tailX = m_PointLeft ? w - pad : pad;
            float head = Mathf.Min(4f, h / 3f);
            float dir = m_PointLeft ? 1f : -1f;

            p.BeginPath();
            p.MoveTo(new Vector2(barX, pad));
            p.LineTo(new Vector2(barX, h - pad));
            p.Stroke();

            p.BeginPath();
            p.MoveTo(new Vector2(tailX, midY));
            p.LineTo(new Vector2(tipX, midY));
            p.Stroke();

            p.BeginPath();
            p.MoveTo(new Vector2(tipX + dir * head, midY - head));
            p.LineTo(new Vector2(tipX, midY));
            p.LineTo(new Vector2(tipX + dir * head, midY + head));
            p.Stroke();
        }
    }
}
