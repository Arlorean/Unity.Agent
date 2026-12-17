using System;
using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;

namespace UnityAgent.Tests
{
    /// <summary>The button relies on Unity's internal list of header items, so these also fail if that list moves.</summary>
    public class InspectorClaudeButtonTests
    {
        FieldInfo m_ItemsField;
        object m_Original;

        [SetUp]
        public void SetUp()
        {
            m_ItemsField = typeof(EditorGUIUtility).GetField("s_EditorHeaderItemsMethods", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsNotNull(m_ItemsField, "Unity no longer keeps its header items in s_EditorHeaderItemsMethods");
            m_Original = m_ItemsField.GetValue(null);
        }

        [TearDown]
        public void TearDown() => m_ItemsField?.SetValue(null, m_Original);

        [Test]
        public void TryRegister_BeforeUnityHasAList_ReturnsFalse()
        {
            m_ItemsField.SetValue(null, null);
            Assert.IsFalse(InspectorClaudeButton.TryRegister());
        }

        [Test]
        public void TryRegister_Twice_AddsOneItemAfterTheOthers()
        {
            var items = (IList)Activator.CreateInstance(m_ItemsField.FieldType);
            items.Add(null);
            m_ItemsField.SetValue(null, items);

            Assert.IsTrue(InspectorClaudeButton.TryRegister());
            Assert.IsTrue(InspectorClaudeButton.TryRegister());

            Assert.AreEqual(2, items.Count);
            Assert.AreEqual(typeof(InspectorClaudeButton), ((Delegate)items[1]).Method.DeclaringType);
        }
    }
}
