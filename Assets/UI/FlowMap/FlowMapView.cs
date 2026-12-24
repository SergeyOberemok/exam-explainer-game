using System;
using ExamCards.Exam;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The map modal: a question's flow (with its answers) or one answer's steps.
    /// This is the frame; <see cref="FlowMapCanvas"/> draws the map. <see cref="PickOneScreen"/> decides which map
    /// to show.
    /// </summary>
    sealed class FlowMapView : ModalView
    {

        readonly Label _title;
        readonly Label _caption;
        readonly Label _empty;
        readonly Label _hint;
        readonly FlowMapCanvas _canvas;

        public FlowMapView(VisualElement root)
            : base(root, "mapOverlay", "mapCloseButton")
        {
            _title = root.Q<Label>("mapTitle");
            _caption = root.Q<Label>("mapCaption");
            _empty = root.Q<Label>("mapEmpty");
            _hint = root.Q<Label>("mapHint");
            _canvas = new FlowMapCanvas(root.Q<ScrollView>("mapScroll"), root.Q("mapCanvas"));

        }

        public override void Dispose()
        {
            _canvas.Dispose();
            base.Dispose();
        }

        public void Open()
        {
            ShowOverlay();
            _canvas.Show();
        }

        public override void Close()
        {
            _canvas.Hide();
            base.Close();
        }

        /// <summary>Forgets the bound map; see <see cref="FlowMapCanvas.Reset"/>.</summary>
        public void Reset() => _canvas.Reset();

        /// <summary>The modal's title: "Map", or which answer's steps it shows.</summary>
        public void SetTitle(string title) => _title.text = title;

        /// <param name="key">What the model shows; the same key again keeps the boxes already laid out.</param>
        public void Bind(FlowMapModel model, string key)
        {
            _caption.text = model.Caption ?? string.Empty;
            _caption.EnableInClassList(HiddenClass, string.IsNullOrEmpty(model.Caption));
            _empty.EnableInClassList(HiddenClass, !model.IsEmpty);
            _canvas.Bind(model, key);
        }
    }
}
