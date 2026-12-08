using UnityEngine;
using UnityEngine.UI;

namespace OdorStudy
{
    internal sealed class RatingPanel
    {
        internal const string Welcome =
            "Welcome to the greenhouse. You will visit a few spots. At each spot, a plant will be highlighted. Please look at it and rate how appealing it looks. Just relax and look around naturally.";
        internal const string Completion = "Thank you. This part is complete.";
        internal const string RemoveHeadset = "Please remove the headset.";

        private const float PanelDistance = 1.2f;
        private const float WorldCanvasScale = 0.00135f;
        private const float RatingDownAngle = 20f;

        private static readonly Vector2 MessageSize = new Vector2(720f, 250f);
        private static readonly Vector2 RatingSize = new Vector2(620f, 186f);
        private static readonly Vector2 HeadsetRatingSize = new Vector2(620f, 216f);
        private static readonly Color PanelColor = new Color(0.045f, 0.075f, 0.058f, 0.98f);
        private static readonly Color ChoiceColor = new Color(0.15f, 0.24f, 0.18f, 1f);
        private static readonly Color SelectedColor = new Color(0.85f, 0.96f, 0.83f, 1f);

        private readonly RectTransform panel;
        private readonly BoxCollider panelCollider;
        private readonly Vector2 ratingSize;
        private readonly RectTransform choices;
        private readonly Text instructions;
        private readonly Image[] choiceBackgrounds = new Image[5];
        private readonly Text[] choiceLabels = new Text[5];
        private readonly Image fade;
        private readonly Text finishText;

        internal RatingPanel(Camera camera, Transform owner, bool headsetPreview = false)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            ratingSize = headsetPreview ? HeadsetRatingSize : RatingSize;

            Canvas world = CreateCanvas("ParticipantPanel", owner, RenderMode.WorldSpace);
            world.worldCamera = camera;
            panel = (RectTransform)world.transform;
            panel.localScale = Vector3.one * WorldCanvasScale;
            panelCollider = world.gameObject.AddComponent<BoxCollider>();

            Image panelBackground = CreateImage("Background", panel, PanelColor);
            Fill(panelBackground.rectTransform);

            instructions = CreateText("Instructions", panel, font, string.Empty, 36);
            Place(instructions.rectTransform, Vector2.zero, new Vector2(640f, 218f));

            choices = CreateRect("Choices", panel);
            Fill(choices);
            Text question = CreateText("Question", choices, font, "How appealing does this plant look?", 36);
            Place(question.rectTransform, new Vector2(0f, 61f), new Vector2(600f, 48f));

            for (int i = 0; i < choiceBackgrounds.Length; i++)
            {
                Image background = CreateImage("Choice" + (i + 1), choices, ChoiceColor);
                Place(background.rectTransform, new Vector2((i - 2) * 96f, 1f), new Vector2(74f, 54f));
                Text number = CreateText("Number", background.rectTransform, font, (i + 1).ToString(), 35);
                Fill(number.rectTransform);
                choiceBackgrounds[i] = background;
                choiceLabels[i] = number;
            }

            Text low = CreateText("LowAnchor", choices, font, "1 = Not at all", 29);
            Place(low.rectTransform, new Vector2(-188f, -61f), new Vector2(224f, 42f));
            Text high = CreateText("HighAnchor", choices, font, "5 = Very", 29);
            Place(high.rectTransform, new Vector2(188f, -61f), new Vector2(206f, 42f));

            Canvas overlay;
            RectTransform completionLayer;
            if (headsetPreview)
            {
                Text hint = CreateText("ControllerHint", choices, font,
                    "Thumbstick left/right   ·   Trigger to confirm", 24);
                hint.color = new Color(0.78f, 0.88f, 0.80f);
                Place(hint.rectTransform, new Vector2(0f, -91f), new Vector2(580f, 28f));

                // An oversized plane near the tracked camera covers both eye views, including their offset.
                float fadeDistance = Mathf.Max(0.08f, camera.nearClipPlane * 2f);
                overlay = CreateHeadsetCanvas("ParticipantFade", camera, fadeDistance, 2400f);

                Canvas completion = CreateHeadsetCanvas("ParticipantCompletion", camera, PanelDistance, 900f);
                completion.sortingOrder = 101;
                completionLayer = (RectTransform)completion.transform;
            }
            else
            {
                overlay = CreateCanvas("ParticipantFade", owner, RenderMode.ScreenSpaceOverlay);
                CanvasScaler scaler = overlay.gameObject.AddComponent<CanvasScaler>();
                scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                scaler.referenceResolution = new Vector2(1280f, 720f);
                completionLayer = (RectTransform)overlay.transform;
            }

            overlay.sortingOrder = 100;
            fade = CreateImage("Black", (RectTransform)overlay.transform, Color.clear);
            Fill(fade.rectTransform);
            finishText = CreateText("Completion", completionLayer, font, RemoveHeadset, 42);
            Place(finishText.rectTransform, Vector2.zero, new Vector2(900f, 160f));

            Hide();
            finishText.gameObject.SetActive(false);
        }

        internal void ShowMessage(string text, Transform viewpoint)
        {
            PlacePanel(viewpoint, MessageSize, 0f);
            instructions.text = text;
            instructions.gameObject.SetActive(true);
            choices.gameObject.SetActive(false);
            panel.gameObject.SetActive(true);
        }

        internal void ShowRating(Transform viewpoint)
        {
            PlacePanel(viewpoint, ratingSize, RatingDownAngle);
            instructions.gameObject.SetActive(false);
            choices.gameObject.SetActive(true);
            Highlight(0);
            panel.gameObject.SetActive(true);
        }

        internal void Highlight(int value)
        {
            for (int i = 0; i < choiceBackgrounds.Length; i++)
            {
                bool selected = value == i + 1;
                choiceBackgrounds[i].color = selected ? SelectedColor : ChoiceColor;
                choiceLabels[i].color = selected ? PanelColor : Color.white;
            }
        }

        internal void Hide()
        {
            panel.gameObject.SetActive(false);
        }

        internal void SetFade(float alpha)
        {
            fade.color = new Color(0f, 0f, 0f, Mathf.Clamp01(alpha));
        }

        internal void ShowFinalOverlay()
        {
            SetFade(1f);
            finishText.gameObject.SetActive(true);
        }

        private void PlacePanel(Transform view, Vector2 size, float downAngle)
        {
            panel.sizeDelta = size;
            panelCollider.size = new Vector3(size.x, size.y, 5f);
            Vector3 direction = Quaternion.Euler(downAngle, 0f, 0f) * Vector3.forward;
            panel.SetPositionAndRotation(view.position + view.rotation * direction * PanelDistance, view.rotation);
        }

        private static Canvas CreateCanvas(string name, Transform parent, RenderMode mode)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform), typeof(Canvas));
            Canvas canvas = obj.GetComponent<Canvas>();
            canvas.renderMode = mode;
            if (mode == RenderMode.WorldSpace)
                obj.transform.SetParent(parent, false);
            return canvas;
        }

        private static Canvas CreateHeadsetCanvas(string name, Camera camera, float distance, float size)
        {
            Canvas canvas = CreateCanvas(name, camera.transform, RenderMode.WorldSpace);
            canvas.worldCamera = camera;
            RectTransform rect = (RectTransform)canvas.transform;
            rect.localPosition = Vector3.forward * distance;
            rect.localScale = Vector3.one * WorldCanvasScale;
            rect.sizeDelta = Vector2.one * size;
            return canvas;
        }

        private static RectTransform CreateRect(string name, RectTransform parent)
        {
            GameObject obj = new GameObject(name, typeof(RectTransform));
            RectTransform rect = (RectTransform)obj.transform;
            rect.SetParent(parent, false);
            return rect;
        }

        private static Image CreateImage(string name, RectTransform parent, Color color)
        {
            Image result = CreateRect(name, parent).gameObject.AddComponent<Image>();
            result.color = color;
            result.raycastTarget = false;
            return result;
        }

        private static Text CreateText(string name, RectTransform parent, Font font, string value, int size)
        {
            Text result = CreateRect(name, parent).gameObject.AddComponent<Text>();
            result.font = font;
            result.fontSize = size;
            result.text = value;
            result.alignment = TextAnchor.MiddleCenter;
            result.color = Color.white;
            result.horizontalOverflow = HorizontalWrapMode.Wrap;
            result.verticalOverflow = VerticalWrapMode.Overflow;
            result.raycastTarget = false;
            return result;
        }

        private static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        private static void Fill(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
