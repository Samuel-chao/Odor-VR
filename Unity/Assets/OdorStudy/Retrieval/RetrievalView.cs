using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OdorStudy.Retrieval
{
    internal struct RetrievalReport
    {
        internal string Keywords;
        internal int Clarity;
        internal int Specificity;
        internal string Origin;
    }

    internal sealed class RetrievalView
    {
        private static readonly Color32 Background = new Color32(15, 20, 23, 255);
        private static readonly Color32 Surface = new Color32(27, 36, 40, 255);
        private static readonly Color32 Raised = new Color32(40, 53, 58, 255);
        private static readonly Color32 InputBackground = new Color32(19, 27, 30, 255);
        private static readonly Color32 Foreground = new Color32(241, 244, 244, 255);
        private static readonly Color32 Muted = new Color32(177, 195, 199, 255);
        private static readonly Color32 Accent = new Color32(144, 217, 204, 255);
        private static readonly Color32 Target = new Color32(255, 226, 78, 255);
        private static readonly string[] Ratings = { "1", "2", "3", "4", "5" };

        private readonly Font font;
        private readonly RectTransform canvas;
        private readonly RectTransform setup;
        private readonly RectTransform instructions;
        private readonly RectTransform task;
        private readonly RectTransform fixation;
        private readonly RectTransform star;
        private readonly RectTransform report;
        private readonly RectTransform finished;
        private readonly RectTransform error;
        private RectTransform visible;

        private readonly InputField participant;
        private readonly Text setupInfo;
        private readonly Button continueSetup;
        private readonly InputField keywords;
        private readonly Button[] clarityButtons;
        private readonly Button[] specificityButtons;
        private readonly Button[] originButtons;
        private readonly Button submit;
        private readonly Text errorMessage;
        private int clarity;
        private int specificity;
        private int origin;

        internal event Action<string> LookupRequested;
        internal event Action StartRequested;
        internal event Action<RetrievalReport> ReportSubmitted;

        internal RetrievalView(GameObject host)
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (EventSystem.current == null)
            {
                var input = new GameObject("RetrievalInput", typeof(EventSystem), typeof(StandaloneInputModule));
                input.transform.SetParent(host.transform, false);
            }

            var ui = new GameObject("RetrievalCanvas", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            ui.transform.SetParent(host.transform, false);
            ui.GetComponent<Canvas>().renderMode = RenderMode.ScreenSpaceOverlay;
            CanvasScaler scaler = ui.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            canvas = (RectTransform)ui.transform;
            Image backdrop = AddImage(canvas, "Background", Background);
            Fill(backdrop.rectTransform);

            setup = Screen("Setup");
            RectTransform setupCard = Card(setup, 640f, 354f);
            Label(setupCard, "Session setup", 34, Foreground, 44, 30, 552, 48);
            Label(setupCard, "Enter the assigned participant ID.", 22, Muted, 44, 86, 552, 38);
            participant = AddInputField(setupCard, "ParticipantId", "P001", 44, 140, 326, 49);
            participant.characterLimit = 4;
            AddButton(setupCard, "Lookup", "Check ID", 390, 140, 206, 49, false,
                () => LookupRequested?.Invoke(participant.text.Trim()));
            setupInfo = Label(setupCard, "", 19, Muted, 44, 204, 552, 60);
            continueSetup = AddButton(setupCard, "Continue", "Continue", 417, 278, 179, 49, true,
                ShowInstructions);
            participant.onValueChanged.AddListener(_ => SetSetupInfo("", false));
            SetSetupInfo("", false);

            instructions = Screen("Instructions");
            RectTransform instructionCard = Card(instructions, 800f, 408f);
            Label(instructionCard, "Sound location task", 34, Foreground, 44, 29, 712, 48);
            Label(instructionCard, "You will hear a tone in one ear. When a star appears, decide whether it is on the same side as the sound.",
                23, Foreground, 44, 94, 712, 70);
            Shortcut(instructionCard, "F", "Same side", 44, 181);
            Shortcut(instructionCard, "J", "Different sides", 353, 181);
            Label(instructionCard, "Press SPACE whenever an image of a scene spontaneously appears in your mind.",
                23, Foreground, 44, 253, 712, 67);
            AddButton(instructionCard, "Start", "Start task", 578, 331, 178, 49, true,
                () => StartRequested?.Invoke());

            task = Screen("Task");
            fixation = CreateRect(task, "Fixation");
            Centre(fixation, 32f, 32f);
            Centre(AddImage(fixation, "Horizontal", Foreground).rectTransform, 28f, 3f);
            Centre(AddImage(fixation, "Vertical", Foreground).rectTransform, 3f, 28f);
            star = CreateRect(task, "TargetStar");
            Centre(star, 60f, 60f);
            RetrievalStar symbol = star.gameObject.AddComponent<RetrievalStar>();
            symbol.color = Target;
            symbol.raycastTarget = false;

            report = Screen("Report");
            RectTransform reportCard = Card(report, 860f, 592f);
            Label(reportCard, "Thought report", 32, Foreground, 40, 22, 780, 47);
            Label(reportCard, "Please type a few words describing the scene.",
                23, Foreground, 40, 83, 780, 32);
            keywords = AddInputField(reportCard, "ReportKeywords", "Enter a few words", 40, 121, 780, 47);

            Label(reportCard, "How clear was the image?", 23, Foreground, 40, 187, 780, 31);
            clarityButtons = ChoiceRow(reportCard, "Clarity", Ratings, 224, 50, 13, value =>
            {
                clarity = value + 1;
                RefreshReport();
            });

            Label(reportCard, "How specific was it?", 23, Foreground, 40, 281, 780, 31);
            specificityButtons = ChoiceRow(reportCard, "Specificity", Ratings, 318, 50, 13, value =>
            {
                specificity = value + 1;
                RefreshReport();
            });
            Label(reportCard, "1  Very general", 17, Muted, 40, 365, 187, 22);
            Label(reportCard, "5  One particular moment", 17, Muted, 236, 365, 263, 22);

            Label(reportCard, "Did it come to mind by itself, or did you deliberately bring it to mind?",
                23, Foreground, 40, 404, 780, 35);
            originButtons = ChoiceRow(reportCard, "Origin", new[] { "By itself", "Deliberately" },
                445, 171, 13, value =>
                {
                    origin = value;
                    RefreshReport();
                });
            submit = AddButton(reportCard, "ReportSubmit", "Submit report", 640, 515, 180, 48, true,
                SubmitReport);
            keywords.onValueChanged.AddListener(_ => RefreshReport());

            finished = Screen("Finished");
            RectTransform endCard = Card(finished, 600f, 186f);
            Label(endCard, "Task complete", 34, Foreground, 38, 36, 524, 46);
            Label(endCard, "Thank you. Please let the experimenter know.", 22, Muted, 38, 98, 524, 46);

            error = Screen("Error");
            RectTransform errorCard = Card(error, 680f, 228f);
            Label(errorCard, "The session could not continue", 29, Foreground, 38, 30, 604, 48);
            errorMessage = Label(errorCard, "", 21, Muted, 38, 94, 604, 96);
        }

        internal void ShowSetup() => Show(setup);

        internal void SetSetupInfo(string message, bool eligible)
        {
            setupInfo.text = message;
            continueSetup.interactable = eligible;
        }

        internal void ShowInstructions() => Show(instructions);

        internal void ShowFixation()
        {
            fixation.gameObject.SetActive(true);
            star.gameObject.SetActive(false);
            Show(task);
        }

        internal void ShowStar(bool right)
        {
            Vector2 position = new Vector2(right ? .78f : .22f, .5f);
            star.anchorMin = star.anchorMax = position;
            star.anchoredPosition = Vector2.zero;
            fixation.gameObject.SetActive(false);
            star.gameObject.SetActive(true);
            Show(task);
        }

        internal void ShowReport()
        {
            clarity = specificity = 0;
            origin = -1;
            keywords.SetTextWithoutNotify("");
            RefreshReport();
            Show(report);
            keywords.ActivateInputField();
        }

        internal void ShowFinished() => Show(finished);

        internal void ShowError(string message)
        {
            errorMessage.text = message;
            Show(error);
        }

        private void Show(RectTransform screen)
        {
            if (visible == screen)
                return;
            if (visible != null)
                visible.gameObject.SetActive(false);
            EventSystem.current?.SetSelectedGameObject(null);
            visible = screen;
            screen.gameObject.SetActive(true);
        }

        private void RefreshReport()
        {
            SetSelected(clarityButtons, clarity - 1);
            SetSelected(specificityButtons, specificity - 1);
            SetSelected(originButtons, origin);
            submit.interactable = !string.IsNullOrWhiteSpace(keywords.text) &&
                clarity != 0 && specificity != 0 && origin >= 0;
        }

        private void SubmitReport()
        {
            if (visible != report || !submit.interactable)
                return;
            submit.interactable = false;
            ReportSubmitted?.Invoke(new RetrievalReport
            {
                Keywords = keywords.text.Trim(),
                Clarity = clarity,
                Specificity = specificity,
                Origin = origin == 0 ? "by_itself" : "deliberate"
            });
        }

        private RectTransform Screen(string name)
        {
            RectTransform screen = CreateRect(canvas, name);
            Fill(screen);
            screen.gameObject.SetActive(false);
            return screen;
        }

        private static RectTransform Card(RectTransform screen, float width, float height)
        {
            RectTransform rect = AddImage(screen, "Card", Surface).rectTransform;
            Centre(rect, width, height);
            return rect;
        }

        private void Shortcut(RectTransform parent, string key, string description, float x, float y)
        {
            Image tile = AddImage(parent, key + " key", Raised);
            Place(tile.rectTransform, x, y, 52, 44);
            Text text = AddText(tile.rectTransform, "Key", key, 25, Accent);
            Fill(text.rectTransform);
            text.alignment = TextAnchor.MiddleCenter;
            Label(parent, description, 22, Foreground, x + 66, y, 210, 44);
        }

        private Button[] ChoiceRow(RectTransform parent, string name, string[] labels, float y,
            float width, float gap, Action<int> choose)
        {
            var choices = new Button[labels.Length];
            for (int index = 0; index < labels.Length; index++)
            {
                int choice = index;
                choices[choice] = AddButton(parent, name + (index + 1), labels[index],
                    40 + index * (width + gap), y, width, 42, false, () => choose(choice));
            }
            return choices;
        }

        private static void SetSelected(Button[] choices, int selected)
        {
            for (int i = 0; i < choices.Length; i++)
            {
                bool active = i == selected;
                choices[i].image.color = active ? Accent : Raised;
                choices[i].GetComponentInChildren<Text>(true).color = active ? Background : Foreground;
            }
        }

        private Button AddButton(RectTransform parent, string name, string label, float x, float y,
            float width, float height, bool primary, Action pressed)
        {
            Image background = AddImage(parent, name, primary ? Accent : Raised);
            Place(background.rectTransform, x, y, width, height);
            Button button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            Text text = AddText(background.rectTransform, "Label", label, 22, primary ? Background : Foreground);
            Fill(text.rectTransform);
            text.alignment = TextAnchor.MiddleCenter;
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color32(221, 235, 234, 255);
            colors.selectedColor = colors.highlightedColor;
            colors.disabledColor = new Color32(135, 144, 146, 195);
            button.colors = colors;
            button.onClick.AddListener(() => pressed());
            return button;
        }

        private InputField AddInputField(RectTransform parent, string name, string placeholder,
            float x, float y, float width, float height)
        {
            Image background = AddImage(parent, name, InputBackground);
            Place(background.rectTransform, x, y, width, height);
            InputField field = background.gameObject.AddComponent<InputField>();
            field.targetGraphic = background;
            field.lineType = InputField.LineType.SingleLine;
            Text value = Label(background.rectTransform, "", 22, Foreground, 14, 0, width - 28, height);
            value.name = "Value";
            value.horizontalOverflow = HorizontalWrapMode.Overflow;
            Text hint = Label(background.rectTransform, placeholder, 21, Muted, 14, 0, width - 28, height);
            hint.name = "Placeholder";
            field.textComponent = value;
            field.placeholder = hint;
            field.customCaretColor = true;
            field.caretColor = Accent;
            return field;
        }

        private Text Label(RectTransform parent, string value, int size, Color color, float x, float y,
            float width, float height)
        {
            Text label = AddText(parent, "Text", value, size, color);
            Place(label.rectTransform, x, y, width, height);
            return label;
        }

        private Text AddText(RectTransform parent, string name, string value, int size, Color color)
        {
            Text label = CreateRect(parent, name).gameObject.AddComponent<Text>();
            label.font = font;
            label.text = value;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAnchor.MiddleLeft;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            label.raycastTarget = false;
            return label;
        }

        private static Image AddImage(RectTransform parent, string name, Color color)
        {
            Image image = CreateRect(parent, name).gameObject.AddComponent<Image>();
            image.color = color;
            return image;
        }

        private static RectTransform CreateRect(Transform parent, string name)
        {
            var child = new GameObject(name, typeof(RectTransform));
            child.transform.SetParent(parent, false);
            return (RectTransform)child.transform;
        }

        private static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Centre(RectTransform rect, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(.5f, .5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(width, height);
        }

        private static void Fill(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }

    internal sealed class RetrievalStar : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            Vector2 center = rectTransform.rect.center;
            float radius = Mathf.Min(rectTransform.rect.width, rectTransform.rect.height) / 2f;
            mesh.AddVert(center, color, Vector2.zero);
            for (int corner = 0; corner < 10; corner++)
            {
                float angle = Mathf.PI / 2f - corner * Mathf.PI / 5f;
                float extent = corner % 2 == 0 ? radius : .45f * radius;
                Vector2 position = center + extent * new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                mesh.AddVert(position, color, Vector2.zero);
                mesh.AddTriangle(0, corner + 1, (corner + 1) % 10 + 1);
            }
        }
    }
}
