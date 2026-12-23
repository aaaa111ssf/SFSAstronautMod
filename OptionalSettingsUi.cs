using System;
using System.Reflection;
using UnityEngine;

namespace AstronautMod
{
    internal static class GameUiCompatibility
    {
        private static readonly MethodInfo drawText = typeof(StatsMenu).GetMethod("DrawText",
            new[] { typeof(int), typeof(string) }) ?? typeof(StatsMenu).GetMethod("DrawText",
            new[] { typeof(int), typeof(string), typeof(bool) });

        internal static void DrawText(StatsMenu menu, int priority, string text)
        {
            if (drawText == null) return;
            drawText.Invoke(menu, drawText.GetParameters().Length == 2
                ? new object[] { priority, text } : new object[] { priority, text, false });
        }
    }

    // The loader scans all mod types before calling Load. Keep UITools out of the
    // assembly references and resolve the three UI entry points together, once.
    internal static class OptionalSettingsUi
    {
        private static MethodInfo createNumber;
        private static PropertyInfo contentSize;
        private static EventInfo changed;
        private static bool attempted;

        internal static void Register(Func<Transform, GameObject> attributes,
            Func<Transform, GameObject> stickers)
        {
            if (attempted) return;
            attempted = true;
            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type menu = assembly.GetType("UITools.ConfigurationMenu");
                    if (menu == null) continue;
                    Type builder = assembly.GetType("UITools.UIToolsBuilder", true);
                    var pages = new[] { ("Attribute", attributes), ("Sticker", stickers) };
                    var add = menu.GetMethod("Add", new[] { typeof(string), pages.GetType() });
                    contentSize = menu.GetProperty("ContentSize");
                    createNumber = builder.GetMethod("CreateNumberInput", new[] {
                        typeof(Transform), typeof(int), typeof(int), typeof(float),
                        typeof(float), typeof(int), typeof(int) });
                    changed = createNumber?.ReturnType.GetEvent("OnValueChangedEvent");
                    if (add == null || contentSize?.PropertyType != typeof(Vector2Int) ||
                        changed?.EventHandlerType != typeof(Action<float>))
                        throw new MissingMemberException("Unsupported UITools settings API");
                    add.Invoke(null, new object[] { "Astronaut", pages });
                    return;
                }
                ModLogger.Info("UITools not installed; optional settings pages disabled");
            }
            catch (Exception error)
            {
                ModLogger.ErrorOnce("UITools settings registration", error);
            }
        }

        internal static Vector2Int ContentSize => (Vector2Int)contentSize.GetValue(null);

        internal static void AddNumber(Transform parent, int width, int height, float value,
            float step, Action<float> apply)
        {
            object input = createNumber.Invoke(null, new object[] { parent, width, height, value, step, 0, 0 });
            changed.AddEventHandler(input, apply);
        }
    }
}
