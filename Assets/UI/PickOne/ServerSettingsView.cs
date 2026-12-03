using System;
using ExamCards.Exam.Api;
using UnityEngine;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The server modal: a URL field with Test, Save and Reset. It only edits and checks the text;
    /// <see cref="PickOneScreen"/> runs the connection test and starts a new round after <see cref="Saved"/>.
    /// </summary>
    sealed class ServerSettingsView
    {
        const string HiddenClass = "search--hidden";

        readonly VisualElement _overlay;
        readonly TextField _input;
        readonly Label _status;
        readonly Button _testButton;
        readonly Button _saveButton;
        readonly Button _resetButton;
        readonly VisualElement _closeButton;

        public ServerSettingsView(VisualElement root)
        {
            _overlay = root.Q("serverOverlay");
            _input = root.Q<TextField>("serverInput");
            _status = root.Q<Label>("serverStatus");
            _testButton = root.Q<Button>("serverTestButton");
            _saveButton = root.Q<Button>("serverSaveButton");
            _resetButton = root.Q<Button>("serverResetButton");
            _closeButton = root.Q("serverCloseButton");

            // The field opens holding an address to edit: a tap places the caret instead of selecting it all.
            _input.textSelection.selectAllOnFocus = false;
            _input.textSelection.selectAllOnMouseUp = false;
            // Autocorrect would rewrite parts of an address while it is typed.
            _input.textEdition.keyboardType = TouchScreenKeyboardType.URL;
            _input.textEdition.autoCorrection = false;

            _overlay.RegisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.RegisterCallback<ClickEvent>(OnCloseClicked);
            _testButton.clicked += OnTest;
            _saveButton.clicked += OnSave;
            _resetButton.clicked += OnReset;
            _input.RegisterValueChangedCallback(OnInputChanged);
        }

        /// <summary>The URL the player wants checked.</summary>
        public event Action<string> TestRequested;

        /// <summary>A valid URL was stored, or the default was restored.</summary>
        public event Action Saved;

        public event Action CloseRequested;

        public bool IsOpen => !_overlay.ClassListContains(HiddenClass);

        public void Dispose()
        {
            _overlay.UnregisterCallback<ClickEvent>(OnOverlayClicked);
            _closeButton.UnregisterCallback<ClickEvent>(OnCloseClicked);
            _testButton.clicked -= OnTest;
            _saveButton.clicked -= OnSave;
            _resetButton.clicked -= OnReset;
            _input.UnregisterValueChangedCallback(OnInputChanged);
        }

        /// <summary>Shows the modal with the URL in use now; <paramref name="message"/> explains why it opened.</summary>
        public void Open(string currentUrl, string message = null)
        {
            _input.SetValueWithoutNotify(currentUrl ?? string.Empty);
            ShowMessage(message ?? Hint(currentUrl));
            _overlay.RemoveFromClassList(HiddenClass);
        }

        public void Close()
        {
            _input.Blur();
            _overlay.AddToClassList(HiddenClass);
        }

        public void ShowMessage(string message) => _status.text = message ?? string.Empty;

        public void SetBusy(bool busy) => _testButton.SetEnabled(!busy);

        void OnInputChanged(ChangeEvent<string> evt) => ShowMessage(Hint(evt.newValue));

        void OnTest() => TestRequested?.Invoke(ApiEndpointStore.Normalize(_input.value));

        void OnSave()
        {
            if (!ApiEndpointStore.TrySave(_input.value, out var error))
            {
                ShowMessage(error);
                return;
            }
            Saved?.Invoke();
        }

        void OnReset()
        {
            ApiEndpointStore.Reset();
            Saved?.Invoke();
        }

        void OnOverlayClicked(ClickEvent evt)
        {
            if (evt.target == _overlay)
                CloseRequested?.Invoke();
        }

        void OnCloseClicked(ClickEvent evt) => CloseRequested?.Invoke();

        /// <summary>Tells what is wrong with the URL as typed, and that a phone can't use localhost.</summary>
        static string Hint(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
                return "Enter the address of the backend, for example http://192.168.1.20:8000";
            if (!ExamApiSettings.TryValidateBaseUrl(url, out var error))
                return error;
            return ApiEndpointStore.IsLoopback(url)
                ? "127.0.0.1 and localhost mean this device. Use the computer's address on your network."
                : string.Empty;
        }
    }
}
