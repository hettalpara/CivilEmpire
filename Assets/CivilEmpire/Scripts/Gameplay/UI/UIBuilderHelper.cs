using UnityEngine;
using UnityEngine.UI;

namespace CivilEmpire.UI
{
    public static class UIBuilderHelper
    {
        public static Font DefaultFont => Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

        public static RectTransform CreatePanel(string name, Transform parent, Color bgColor, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
            go.GetComponent<Image>().color = bgColor;
            return rt;
        }

        public static Text CreateText(string name, Transform parent, string text, int fontSize, Color color, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Text));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(8, 2);
            rt.offsetMax = new Vector2(-8, -2);

            var t = go.GetComponent<Text>();
            t.font = DefaultFont;
            t.text = text;
            t.fontSize = fontSize;
            t.color = color;
            t.alignment = align;
            t.supportRichText = true;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        public static Button CreateButton(string name, Transform parent, string label, Color bgColor, UnityEngine.Events.UnityAction onClick, int fontSize = 18)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.color = bgColor;

            var btn = go.GetComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(onClick);

            var txt = CreateText("Label", rt, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            txt.raycastTarget = false;
            return btn;
        }

        public static InputField CreateInputField(string name, Transform parent, string placeholderText, string initialValue = "", int fontSize = 16)
        {
            var bg = CreatePanel(name, parent, new Color(0.14f, 0.18f, 0.25f, 1f), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var ph = CreateText("Placeholder", bg, placeholderText, fontSize, new Color(0.62f, 0.68f, 0.78f, 0.8f), TextAnchor.MiddleLeft);
            ph.fontStyle = FontStyle.Italic;
            var txt = CreateText("Text", bg, initialValue, fontSize, Color.white, TextAnchor.MiddleLeft);
            txt.supportRichText = false;

            var field = bg.gameObject.AddComponent<InputField>();
            field.targetGraphic = bg.GetComponent<Image>();
            field.placeholder = ph;
            field.textComponent = txt;
            field.text = initialValue ?? string.Empty;
            return field;
        }

        public static Transform CreateScrollColumn(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, int spacing = 8)
        {
            var root = CreatePanel(name, parent, new Color(0.10f, 0.13f, 0.18f, 0.82f), anchorMin, anchorMax, Vector2.zero, Vector2.zero);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;

            var viewport = CreatePanel("Viewport", root, new Color(0, 0, 0, 0.01f), Vector2.zero, Vector2.one, new Vector2(4, 4), new Vector2(-4, -4));
            viewport.gameObject.AddComponent<RectMask2D>();
            scroll.viewport = viewport;

            var content = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            var contentRt = content.GetComponent<RectTransform>();
            contentRt.SetParent(viewport, false);
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;

            var vlg = content.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var fitter = content.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            scroll.content = contentRt;
            return contentRt;
        }
    }
}
