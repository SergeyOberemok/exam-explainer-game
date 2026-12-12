using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The map modal: a question's flow (with its answers), its resolution after answering, or one answer's steps.
    /// This is the frame; <see cref="FlowMapCanvas"/> draws the map. <see cref="PickOneScreen"/> decides which map
    /// to show.
    /// </summary>
    sealed class FlowMapView
    {
        const string HiddenClass = "map--hidden";
        const string IsHiddenClass = "is-hidden";
        const string ActiveTabClass = "map__tab--active";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly VisualElement _tabs;
        readonly VisualElement _questionTab;
        readonly VisualElement _resolutionTab;
        readonly Label _title;
        readonly Label _caption;
        readonly Label _empty;
        readonly Label _hint;
        readonly FlowMapCanvas _canvas;

        public FlowMapView(VisualElement root)
        {
            _overlay = root.Q("mapOverlay");
            _closeButton = root.Q("mapCloseButton");
            _tabs = root.Q("mapTabs");
            _questionTab = root.Q("mapQuestionTab");
            _resolutionTab = root.Q("mapResolutionTab");
            _title = root.Q<Label>("mapTitle");
            _caption = root.Q<Label>("mapCaption");
            _empty = root.Q<Label>("mapEmpty");
            _hint = root.Q<Label>("mapHint");
            _canvas = new FlowMapCanvas(root.Q<ScrollView>("mapScroll"), root.Q("mapCanvas"));

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _questionTab.RegisterCallback<ClickEvent>(OnQuestionTabClicked);
            _resolutionTab.RegisterCallback<ClickEvent>(OnResolutionTabClicked);
        }

        public event Action CloseRequested;

        /// <summary>The player clicked a tab.</summary>
        public event Action<FlowMapKind> KindRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _canvas.Dispose();
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _questionTab.UnregisterCallback<ClickEvent>(OnQuestionTabClicked);
            _resolutionTab.UnregisterCallback<ClickEvent>(OnResolutionTabClicked);
        }

        public void Open()
        {
            _overlay.RemoveFromClassList(HiddenClass);
            _canvas.Show();
        }

        public void Close()
        {
            _canvas.Hide();
            _overlay.AddToClassList(HiddenClass);
        }

        /// <summary>Forgets the bound map; see <see cref="FlowMapCanvas.Reset"/>.</summary>
        public void Reset() => _canvas.Reset();

        /// <summary>
        /// The tabs show only once both maps exist, that is, after answering a resolved question, and never over
        /// an answer's steps.
        /// </summary>
        public void SetTabs(bool hasResolution, FlowMapKind active)
        {
            hasResolution &= active != FlowMapKind.Answer;
            _tabs.EnableInClassList(IsHiddenClass, !hasResolution);
            _hint.text = hasResolution ? "[M] or [Esc] Close   ·   [←] [→] Switch map" : "[M] or [Esc] Close";
            _questionTab.EnableInClassList(ActiveTabClass, active == FlowMapKind.Question);
            _resolutionTab.EnableInClassList(ActiveTabClass, active == FlowMapKind.Resolution);
        }

        /// <summary>The modal's title: "Map", or which answer's steps it shows.</summary>
        public void SetTitle(string title) => _title.text = title;

        /// <param name="key">What the model shows; the same key again keeps the boxes already laid out.</param>
        public void Bind(FlowMapModel model, string key)
        {
            _caption.text = model.Caption ?? string.Empty;
            _caption.EnableInClassList(IsHiddenClass, string.IsNullOrEmpty(model.Caption));
            _empty.EnableInClassList(IsHiddenClass, !model.IsEmpty);
            _canvas.Bind(model, key);
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            // Only a click on the dimmed backdrop itself, not on the panel.
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();

        void OnQuestionTabClicked(ClickEvent evt) => KindRequested?.Invoke(FlowMapKind.Question);

        void OnResolutionTabClicked(ClickEvent evt) => KindRequested?.Invoke(FlowMapKind.Resolution);
    }
}
