using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;

namespace QuestMediaCenter
{
    /// <summary>
    /// Builds the world-space uGUI used by the app from code, so the scene needs no hand-made prefabs.
    /// Layout is done with Horizontal/Vertical layout groups + LayoutElements.
    /// </summary>
    public static class UIFactory
    {
        public static readonly Color PanelBg = new Color(0.06f, 0.065f, 0.08f, 0.94f);
        public static readonly Color RowBg = new Color(0.13f, 0.14f, 0.17f, 1f);
        public static readonly Color ButtonBg = new Color(0.19f, 0.2f, 0.25f, 1f);
        public static readonly Color ButtonHover = new Color(0.27f, 0.3f, 0.4f, 1f);
        public static readonly Color Accent = new Color(0.36f, 0.56f, 1f, 1f);
        public static readonly Color TextColor = new Color(0.93f, 0.94f, 0.97f, 1f);
        public static readonly Color DimText = new Color(0.62f, 0.65f, 0.72f, 1f);
        public static readonly Color Good = new Color(0.35f, 0.85f, 0.5f, 1f);
        public static readonly Color Bad = new Color(1f, 0.45f, 0.4f, 1f);

        /// <summary>World-space canvas. sizePx is in canvas units; metersPerUnit scales it into the world.</summary>
        public static Canvas WorldCanvas(string name, Transform parent, Vector2 sizePx, float metersPerUnit, Camera eventCamera, bool interactive)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = eventCamera;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 2f;
            if (interactive) go.AddComponent<TrackedDeviceGraphicRaycaster>();
            var rt = (RectTransform)go.transform;
            rt.sizeDelta = sizePx;
            rt.localScale = Vector3.one * metersPerUnit;
            return canvas;
        }

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        public static void Stretch(RectTransform rt, float left = 0, float right = 0, float top = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static Image Panel(Transform parent, string name, Color color)
        {
            var rt = Rect(parent, name);
            Stretch(rt);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static VerticalLayoutGroup VerticalLayout(GameObject go, int padding, float spacing)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.padding = new RectOffset(padding, padding, padding, padding);
            v.spacing = spacing;
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return v;
        }

        public static RectTransform Row(Transform parent, string name, float height, float spacing = 12f)
        {
            var rt = Rect(parent, name);
            var h = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = true;
            h.childAlignment = TextAnchor.MiddleLeft;
            var le = rt.gameObject.AddComponent<LayoutElement>();
            le.minHeight = height;
            le.preferredHeight = height;
            return rt;
        }

        public static LayoutElement Size(Component c, float preferredWidth = -1, float flexibleWidth = -1, float preferredHeight = -1)
        {
            var le = c.GetComponent<LayoutElement>();
            if (le == null) le = c.gameObject.AddComponent<LayoutElement>();
            if (preferredWidth >= 0) { le.preferredWidth = preferredWidth; le.minWidth = preferredWidth; }
            if (flexibleWidth >= 0) le.flexibleWidth = flexibleWidth;
            if (preferredHeight >= 0) { le.preferredHeight = preferredHeight; le.minHeight = preferredHeight; }
            return le;
        }

        public static TextMeshProUGUI Label(Transform parent, string text, float fontSize, TextAlignmentOptions align, Color? color = null)
        {
            var rt = Rect(parent, "Label");
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color ?? TextColor;
            t.raycastTarget = false;
            t.richText = true;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Ellipsis;
            return t;
        }

        public static Button Button(Transform parent, string label, float fontSize, Action onClick, out TextMeshProUGUI text)
        {
            var rt = Rect(parent, "Button " + label);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = Color.white;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            var colors = btn.colors;
            colors.normalColor = ButtonBg;
            colors.highlightedColor = ButtonHover;
            colors.pressedColor = Accent;
            colors.selectedColor = ButtonBg; // don't stay lit after a click
            colors.disabledColor = new Color(0.12f, 0.12f, 0.14f, 0.6f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.06f;
            btn.colors = colors;
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            text = Label(rt, label, fontSize, TextAlignmentOptions.Center);
            Stretch(text.rectTransform, 14, 14, 0, 0);
            return btn;
        }

        public static Button Button(Transform parent, string label, float fontSize, Action onClick)
        {
            return Button(parent, label, fontSize, onClick, out _);
        }

        public static Slider Slider(Transform parent, string name, float min = 0, float max = 1, float value = 0)
        {
            var root = Rect(parent, name);
            var slider = root.gameObject.AddComponent<Slider>();

            var bg = Rect(root, "Background");
            bg.anchorMin = new Vector2(0, 0.38f);
            bg.anchorMax = new Vector2(1, 0.62f);
            bg.offsetMin = bg.offsetMax = Vector2.zero;
            var bgImg = bg.gameObject.AddComponent<Image>();
            bgImg.color = RowBg;

            var fillArea = Rect(root, "Fill Area");
            fillArea.anchorMin = new Vector2(0, 0.38f);
            fillArea.anchorMax = new Vector2(1, 0.62f);
            fillArea.offsetMin = fillArea.offsetMax = Vector2.zero;
            var fill = Rect(fillArea, "Fill");
            fill.sizeDelta = Vector2.zero;
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.color = Accent;
            fillImg.raycastTarget = false;

            var handleArea = Rect(root, "Handle Slide Area");
            Stretch(handleArea, 14, 14, 0, 0);
            var handle = Rect(handleArea, "Handle");
            handle.anchorMin = new Vector2(0, 0);
            handle.anchorMax = new Vector2(0, 1);
            handle.sizeDelta = new Vector2(28, 0);
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = TextColor;

            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = handleImg;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(value);
            slider.navigation = new Navigation { mode = Navigation.Mode.None };
            var colors = slider.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = Accent;
            colors.pressedColor = Accent;
            colors.selectedColor = Color.white;
            slider.colors = colors;
            return slider;
        }

        public static void SetVisible(Component c, bool visible)
        {
            if (c != null && c.gameObject.activeSelf != visible) c.gameObject.SetActive(visible);
        }

        /// <summary>Stops names like "&lt;Untitled&gt;" being read as TextMeshPro rich-text tags.</summary>
        public static string Escape(string s) => s == null ? "" : s.Replace("<", "‹").Replace(">", "›");

        public static string FormatTime(double seconds)
        {
            if (double.IsNaN(seconds) || seconds < 0) seconds = 0;
            int s = (int)seconds;
            int h = s / 3600;
            int m = (s / 60) % 60;
            int sec = s % 60;
            return h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m}:{sec:00}";
        }
    }
}
