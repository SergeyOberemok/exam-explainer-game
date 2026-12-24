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
    sealed class ServerSettingsView : ModalView
    {
        readonly TextField _input;
        readonly Label _status;
        readonly Button _testButton;
        readonly Button _saveButton;
        readonly Button _resetButton;

        public ServerSettingsView(VisualElement root)
            : base(root, "serverOverlay", "serverCloseButton")
        {
            _input = root.Q<TextField>("serverInput");
            _status = root.Q<Label>("serverStatus");
            _testButton = root.Q<Button>("serverTestButton");
            _saveButton = root.Q<Button>("serverSaveButton");
            _resetButton = root.Q<Button>("serverResetButton");

            // The field opens holding an address to edit: a tap places the caret instead of selecting it all.
            _input.textSelection.selectAllOnFocus = false;
            _input.textSelection.selectAllOnMouseUp = false;
            // Autocorrect would rewrite parts of an address while it is typed.
            _input.textEdition.keyboardType = TouchScreenKeyboardType.URL;
            _input.textEdition.autoCorrection = false;

            Subscriptions.Click(_testButton, OnTest);
            Subscriptions.Click(_saveButton, OnSave);
            Subscriptions.Click(_resetButton, OnReset);
            Subscriptions.On<ChangeEvent<string>>(_input, OnInputChanged);
        }

        /// <summary>The URL the player wants checked.</summary>
        public event Action<string> TestRequested;

        /// <summary>A valid URL was stored, or the default was restored.</summary>
        public event Action Saved;

        /// <summary>Shows the modal with the URL in use now; <paramref name="message"/> explains why it opened.</summary>
        public void Open(string currentUrl, string message = null)
        {
            _input.SetValueWithoutNotify(currentUrl ?? string.Empty);
            ShowMessage(message ?? Hint(currentUrl));
            ShowOverlay();
        }

        public override void Close()
        {
            _input.Blur();
            base.Close();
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
