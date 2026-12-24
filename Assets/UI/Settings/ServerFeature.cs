using System;
using ExamCards.Exam.Api;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The API server modal: edits, tests and saves the address of the question server.</summary>
    sealed class ServerFeature : IModal, IDisposable
    {
        const string FirstRunText = "Set the address of the question server. This device can't reach 127.0.0.1.";
        const string CheckingText = "Checking…";
        const string ReachableText = "Connected.";

        readonly GameContext _game;
        readonly ServerSettingsView _view;
        readonly RequestScope _test = new();

        public ServerFeature(VisualElement root, GameContext game)
        {
            _game = game;
            _view = new ServerSettingsView(root);
            _view.CloseRequested += Close;
            _view.TestRequested += Test;
            _view.Saved += OnSaved;
        }

        /// <summary>A new address was saved, and <see cref="GameContext.Service"/> dropped.</summary>
        public event Action Changed;

        public bool IsOpen => _view.IsOpen;

        public void Open(string message = null)
        {
            _game.Modals.CloseAll(this);
            _view.Open(GameContext.ServerUrl, message);
        }

        /// <summary>On a device nothing listens on the default loopback address, so it asks for the server.</summary>
        public void OpenOnFirstRun()
        {
            if (ApiEndpointStore.Saved == null && ApiEndpointStore.IsLoopback(ExamApiSettings.Load().BaseUrl))
                Open(FirstRunText);
        }

        public void HandleKeys()
        {
            if (Keys.Escape)
                Close();
        }

        public void Close()
        {
            _test.Cancel();
            _view.SetBusy(false);
            _view.Close();
        }

        public void Dispose()
        {
            _test.Dispose();
            _view.Dispose();
        }

        void Test(string url)
        {
            _view.ShowMessage(CheckingText);
            _view.SetBusy(true);
            _test.Run(token => ApiEndpointStore.CheckAsync(url, ExamApiSettings.Load().TimeoutSeconds, token),
                problem => ShowResult(problem ?? ReachableText),
                e => ShowResult(e.Message));
        }

        void ShowResult(string message)
        {
            _view.SetBusy(false);
            _view.ShowMessage(message);
        }

        void OnSaved()
        {
            Close();
            _game.DropService();
            Changed?.Invoke();
        }
    }
}
