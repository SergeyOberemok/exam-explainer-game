using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The map modal: a question's flow (with its answers) or one answer's steps.
    /// This is the frame; <see cref="FlowMapCanvas"/> draws the map. <see cref="PickOneScreen"/> decides which map
    /// to show.
    /// </summary>
    sealed class FlowMapView
    {
        const string HiddenClass = "map--hidden";
        const string IsHiddenClass = "is-hidden";

        readonly VisualElement _overlay;
        readonly VisualElement _closeButton;
        readonly Label _title;
        readonly Label _caption;
        readonly Label _empty;
        readonly Label _hint;
        readonly FlowMapCanvas _canvas;

        public FlowMapView(VisualElement root)
        {
            _overlay = root.Q("mapOverlay");
            _closeButton = root.Q("mapCloseButton");
            _title = root.Q<Label>("mapTitle");
            _caption = root.Q<Label>("mapCaption");
            _empty = root.Q<Label>("mapEmpty");
            _hint = root.Q<Label>("mapHint");
            _canvas = new FlowMapCanvas(root.Q<ScrollView>("mapScroll"), root.Q("mapCanvas"));

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
        }

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _canvas.Dispose();
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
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
    }
}
