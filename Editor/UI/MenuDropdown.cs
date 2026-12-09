using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

namespace UnityAgent
{
    /// <summary>One entry in a <see cref="MenuDropdown"/> or <see cref="PopupMenu"/>.</summary>
    public sealed class MenuEntry
    {
        public string Label = "";
        public string Tooltip = "";
        public bool Checked;
        public bool Enabled = true;
        public bool Separator;
        public Action Action;

        public static MenuEntry Line() => new MenuEntry { Separator = true };
    }

    /// <summary>
    /// UI Toolkit pop-up menus (GenericDropdownMenu) with a tooltip on every item.
    /// Clicking away or pressing Escape closes the menu without doing anything.
    /// </summary>
    public static class PopupMenu
    {
        /// <summary>Shows a menu under <paramref name="anchor"/> (world space rect) owned by <paramref name="target"/>.</summary>
        public static void Show(VisualElement target, Rect anchor, IList<MenuEntry> entries, bool matchWidth = false)
        {
            var menu = new GenericDropdownMenu();
            var tooltips = new List<string>();
            foreach (var e in entries)
            {
                if (e.Separator) { menu.AddSeparator(""); continue; }
                if (e.Enabled && e.Action != null)
                {
                    var action = e.Action;
                    menu.AddItem(e.Label, e.Checked, () => action());
                }
                else menu.AddDisabledItem(e.Label, e.Checked);
                tooltips.Add(e.Tooltip ?? "");
            }
            // Items are ordinary elements: give each its tooltip (separators are skipped).
            var items = menu.contentContainer.Query<VisualElement>(className: GenericDropdownMenu.itemUssClassName).ToList();
            for (int i = 0; i < items.Count && i < tooltips.Count; i++)
                if (!string.IsNullOrEmpty(tooltips[i])) items[i].tooltip = tooltips[i];
            menu.DropDown(anchor, target, matchWidth ? DropdownMenuSizeMode.Fixed : DropdownMenuSizeMode.Auto);
        }

        /// <summary>Shows a menu at a point (world space), e.g. where the user clicked.</summary>
        public static void ShowAt(VisualElement target, Vector2 worldPosition, IList<MenuEntry> entries) =>
            Show(target, new Rect(worldPosition, new Vector2(1, 1)), entries);

        /// <summary>
        /// A non-blocking confirmation: a small menu at the click point with a description and one confirm item.
        /// Clicking away or Escape cancels.
        /// </summary>
        public static void Confirm(VisualElement target, Vector2 worldPosition, string description, string confirmLabel, Action onConfirm)
        {
            var entries = new List<MenuEntry>();
            if (!string.IsNullOrEmpty(description))
            {
                var shown = description.Length > 80 ? description.Substring(0, 77) + "…" : description;
                entries.Add(new MenuEntry { Label = shown.Replace("/", "∕"), Tooltip = description, Enabled = false });
                entries.Add(MenuEntry.Line());
            }
            entries.Add(new MenuEntry { Label = confirmLabel, Action = onConfirm, Tooltip = description });
            ShowAt(target, worldPosition, entries);
        }
    }

    /// <summary>A compact dropdown button (label + arrow) that opens a <see cref="PopupMenu"/>.</summary>
    public class MenuDropdown : Button
    {
        readonly Label m_Text;
        Func<IList<MenuEntry>> m_Entries;

        public string Text
        {
            get => m_Text.text;
            set => m_Text.text = value;
        }

        public MenuDropdown(Func<IList<MenuEntry>> entries)
        {
            m_Entries = entries;
            AddToClassList("ua-menu-dropdown");
            m_Text = new Label();
            m_Text.AddToClassList("ua-menu-dropdown-text");
            Add(m_Text);
            var arrow = new VisualElement();
            arrow.AddToClassList("unity-base-popup-field__arrow");
            arrow.AddToClassList("ua-menu-dropdown-arrow");
            Add(arrow);
            clicked += Open;
        }

        public void Open()
        {
            var entries = m_Entries?.Invoke();
            if (entries == null || entries.Count == 0) return;
            PopupMenu.Show(this, worldBound, entries.ToList(), matchWidth: false);
        }
    }
}
