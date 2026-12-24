using System;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The panel of one domain on the capability map, from its box's "i".</summary>
    sealed class DomainPanelFeature : IModal, IDisposable
    {
        readonly GameContext _game;
        readonly CapabilityMapDomainView _view;
        readonly Func<string, DomainDetails> _detailsOf;

        /// <param name="detailsOf">What may show of a domain now, by its key.</param>
        public DomainPanelFeature(VisualElement root, GameContext game, Func<string, DomainDetails> detailsOf)
        {
            _game = game;
            _detailsOf = detailsOf;
            _view = new CapabilityMapDomainView(root);
            _view.CloseRequested += Close;
        }

        public bool IsOpen => _view.IsOpen;

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
        }

        public void Open(string domainKey)
        {
            if (_game.View == ScreenView.CapabilityMap)
                _view.Open(_detailsOf(domainKey));
        }

        /// <summary>What was learned changed: shows the open domain again.</summary>
        public void Refresh()
        {
            if (IsOpen)
                _view.Refresh(_detailsOf(_view.DomainKey));
        }

        public void Close() => _view.Close();

        public void Dispose() => _view.Dispose();
    }
}
