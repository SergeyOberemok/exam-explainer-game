using System;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using static ExamCards.UI.UiElements;

namespace ExamCards.UI
{
    /// <summary>
    /// The question view: shows the session's question, takes answers, tries, 50/50s and Reveals, and once it is
    /// revealed its debrief. What the key holds shows only once <see cref="ExamSession.IsRevealed"/>.
    /// </summary>
    sealed class QuestionFeature : IDisposable
    {
        const string AnswerFailedText = "Could not check that answer. Pick again to retry.";
        const string FiftyFiftyFailedText = "50/50 is unavailable right now. Try again.";
        const string RevealFailedText = "Reveal is unavailable right now. Try again.";
        const string NoRevealLeftText = "No Reveal left: earn one on a secret crate.";
        const string SkillEarnedText = "Skill unlocked: Reveal +1";
        const string LoadingText = "Loading question…";
        const string ActiveTabClass = "panel-tab--active";

        enum Tab
        {
            Debrief,
            Question,
        }

        readonly GameContext _game;
        readonly CampaignFeature _campaign;
        readonly QuestionMapFeature _map;
        readonly AnswerInfoFeature _answerInfo;

        readonly QuestionHeadView _head;
        readonly QuestionTextView _text;
        readonly DebriefView _debrief;
        readonly AnswerCardsView _cards;
        readonly QuestionToolsView _tools;
        readonly PlaySplitView _split;
        readonly VisualElement _tabs;
        readonly VisualElement _debriefTab;
        readonly VisualElement _questionTab;
        readonly Subscriptions _subscriptions = new();

        /// <summary>The whole original text shows, with its scenario paragraph; reset per question.</summary>
        bool _wholeText;

        /// <summary>
        /// The tab chosen; <see cref="ShownTab"/> is the one that shows. Reset per question and once it is revealed,
        /// so an answer opens the debrief.
        /// </summary>
        Tab _tab;

        public QuestionFeature(VisualElement root, GameContext game, CampaignFeature campaign, QuestionMapFeature map,
            AnswerInfoFeature answerInfo, VisualTreeAsset cardTemplate)
        {
            _game = game;
            _campaign = campaign;
            _map = map;
            _answerInfo = answerInfo;

            _head = new QuestionHeadView(root);
            _head.WholeTextToggled += ToggleWholeText;
            _text = new QuestionTextView(root);
            _text.Read += () => _split.SetFocus(PlayFocus.Question);
            _debrief = new DebriefView(root);
            var cardsRow = root.Q("cardsRow");
            _cards = new AnswerCardsView(cardsRow, cardTemplate);
            _cards.Selected += Pick;
            _cards.ExpandRequested += _ => _split.SetFocus(PlayFocus.Cards);
            _cards.InfoRequested += answerInfo.Open;
            _cards.StepsRequested += map.OpenAnswer;
            _split = new PlaySplitView(root.Q("playSplit"), root.Q("questionSection"), root.Q("splitDivider"), cardsRow);
            _tools = new QuestionToolsView(root);
            _tools.FiftyFiftyRequested += Eliminate;
            _tools.RevealRequested += Reveal;
            _tools.ShowAnswerRequested += GiveUp;
            _tools.NextRequested += GoOn;
            _tools.BackRequested += () => LeaveRequested?.Invoke();
            _tools.EndGameRequested += () => EndGameRequested?.Invoke();
            _tabs = root.Q("panelTabs");
            _debriefTab = root.Q("debriefTab");
            _questionTab = root.Q("questionTab");
            _subscriptions.Click(_debriefTab, () => ShowTab(Tab.Debrief));
            _subscriptions.Click(_questionTab, () => ShowTab(Tab.Question));

            // A page over the question stands in for it, so the question shows whole.
            map.Opening += _text.CompleteTyping;
            answerInfo.Opening += _text.CompleteTyping;
            campaign.Opening += _text.CompleteTyping;
        }

        /// <summary>The question was answered, tried or given up: save it, and count it.</summary>
        public event Action Played;

        /// <summary>The question was drawn again, so the header's numbers may have changed.</summary>
        public event Action Rendered;

        /// <summary>Back to the board, or the freeflow home.</summary>
        public event Action LeaveRequested;

        /// <summary>Next in a freeflow game: search for another question.</summary>
        public event Action NextQuestionRequested;

        public event Action EndGameRequested;

        ExamSession Session => _game.Session;

        /// <summary>
        /// Next can leave the question: once answered, and in freeflow once revealed too, since a freeflow question
        /// left unsolved in exploration has no crate saying TRY AGAIN to come back through.
        /// </summary>
        bool CanMoveOn => Session is { IsCurrentAnswered: true } && (!_game.IsFreeflow || Session.IsRevealed);

        /// <summary>The tab that shows: before the question is revealed there is no debrief.</summary>
        Tab ShownTab => Session.IsRevealed ? _tab : Tab.Question;

        // ---------- showing ----------

        /// <summary>Shows the session's question.</summary>
        /// <param name="type">False to show an unanswered question whole at once, such as one being returned to.</param>
        public void Show(bool type)
        {
            _text.Clear();
            _answerInfo.Close();
            _map.Close();
            _tools.ShowStatus(null);
            _wholeText = false;
            _tab = Tab.Debrief;
            _text.ResetGroups();
            var count = Session.Current.Answers.Count;
            _cards.Clear();
            _cards.SetCount(count);
            _split.SetCardCount(count);
            // A new question is read first; the cards wait in one row until the player wants them.
            _split.SetFocus(PlayFocus.Question);
            Render(type);
        }

        /// <summary>Leaves the question; its session keeps everything.</summary>
        public void Hide()
        {
            _text.Clear();
            _map.Close();
            _answerInfo.Close();
            _tools.ShowStatus(null);
        }

        /// <summary>No question: another round loads.</summary>
        public void Reset()
        {
            Hide();
            _map.Reset();
            _answerInfo.Reset();
            _cards.Clear();
            _debrief.Hide();
            _tools.Clear();
            _text.ShowMessage(LoadingText);
        }

        /// <summary>Shows why there is no question.</summary>
        public void ShowMessage(string message) => _text.ShowMessage(message);

        public void ShowGameKind() => _tools.ShowGameKind(_game.IsFreeflow);

        /// <summary>
        /// Draws the current text and state: a new question, an answer, a 50/50, another tab. A redraw leaves typing
        /// that still runs alone.
        /// </summary>
        public void Render(bool type = false)
        {
            var session = Session;
            if (session == null)
                return;
            var revealed = session.IsRevealed;
            var explainer = _game.Explainer;
            var debrief = ShownTab == Tab.Debrief;

            _tabs.SetVisible(revealed);
            _debriefTab.EnableInClassList(ActiveTabClass, debrief);
            _questionTab.EnableInClassList(ActiveTabClass, !debrief);
            _head.Bind(session, _wholeText && !debrief, _game.Service is IQuestionFlags { CanFlag: true });
            _text.Bind(session, debrief, _wholeText, type);
            _debrief.Bind(session.Current, revealed ? session.CurrentReview : null, explainer, debrief);
            _campaign.RenderQuestion(debrief);
            _cards.Bind(session, explainer);
            _tools.Bind(session, _game.Run?.CorrectStreak ?? session.CorrectStreak, NextText, _game.IsFreeflow);

            // An answer or a 50/50 that lands while one of these is open shows in it.
            _map.Refresh();
            _answerInfo.Refresh();
            Rendered?.Invoke();
        }

        public void Dispose()
        {
            _map.Opening -= _text.CompleteTyping;
            _answerInfo.Opening -= _text.CompleteTyping;
            _campaign.Opening -= _text.CompleteTyping;
            _text.Dispose();
            _split.Dispose();
            _head.Dispose();
            _tools.Dispose();
            _subscriptions.Dispose();
        }

        string NextText =>
            !CanMoveOn ? null
            : _game.IsFreeflow ? "Next Question"
            : _campaign.ContinueOffer != null ? "Continue [Enter]"
            : "Back to Board";

        /// <summary>
        /// The original text normally shows without its scenario paragraph (the chapter stands for it); the chapter
        /// chip, or ORIGINAL on a decomposed question, brings the whole text back for the current question.
        /// </summary>
        void ToggleWholeText()
        {
            if (Session == null)
                return;
            _wholeText = !_wholeText;
            // The text it changes is on the question tab.
            _tab = Tab.Question;
            _split.SetFocus(PlayFocus.Question);
            Render();
        }

        /// <summary>Switches what the panel shows, which has tabs once the question is revealed.</summary>
        void ShowTab(Tab tab)
        {
            if (Session is not { IsRevealed: true })
                return;
            // The question may still be typing, into rows another tab hides.
            _text.CompleteTyping();
            _tab = tab;
            // Every tab is something to read.
            _split.SetFocus(PlayFocus.Question);
            Render();
        }

        /// <summary>
        /// Once the answer's explanation shows, the question panel gets the room back to read it. A pick that leaves
        /// the question open (multi-select, a wrong try while exploring) stays on the cards.
        /// </summary>
        void ReadDebrief()
        {
            if (!Session.IsRevealed)
                return;
            // Also from the question's tab.
            _tab = Tab.Debrief;
            _split.SetFocus(PlayFocus.Question);
        }

        // ---------- playing ----------

        void Pick(int index)
        {
            var session = Session;
            if (session == null || session.IsBusy)
                return;
            if (session.IsCurrentAnswered)
            {
                // Exploring: another try needs no request.
                if (session.Try(index))
                    ShowExploration();
                return;
            }
            if (!session.IsEliminated(index) && !session.IsPicked(index))
                Send(token => session.AnswerAsync(index, token), AnswerFailedText);
        }

        void GiveUp()
        {
            if (Session != null && Session.GiveUp())
                ShowExploration();
        }

        /// <summary>Redraws after a try or a give-up, which only the device knows of, and keeps it.</summary>
        void ShowExploration()
        {
            _tools.ShowStatus(null);
            ReadDebrief();
            Render();
            Played?.Invoke();
        }

        void Eliminate()
        {
            var session = Session;
            if (session is not { CanEliminate: true })
                return;
            // What the 50/50 removes is on the cards.
            _split.SetFocus(PlayFocus.Cards);
            Send(token => session.EliminateAsync(token), FiftyFiftyFailedText);
        }

        void Reveal()
        {
            var session = Session;
            if (session is not { CanReveal: true })
                return;
            // The card the Reveal points at is on the cards side.
            _split.SetFocus(PlayFocus.Cards);
            Send(token => session.RevealAsync(token), RevealFailedText);
        }

        /// <summary>
        /// Sends an answer, a 50/50 or a Reveal and redraws when it ends. A failure keeps the question as it was and
        /// shows <paramref name="failureText"/>.
        /// </summary>
        void Send(Func<CancellationToken, Task> request, string failureText)
        {
            // Not active after the screen is disabled; a late input then has no round to act on.
            if (!_game.Round.IsActive)
                return;
            var session = Session;
            var wasRevealed = session.IsRevealed;
            _tools.ShowStatus(null);
            _game.Round.RunShared(
                async token =>
                {
                    var pending = request(token);
                    Render(); // The session is busy now, so 50/50 shows as unavailable.
                    await pending;
                    return true;
                },
                _ =>
                {
                    if (session != Session)
                        return;
                    if (!wasRevealed)
                        ReadDebrief();
                    Render();
                    AnnounceSkill();
                    // The last answer stops the board's clock.
                    Played?.Invoke();
                },
                e =>
                {
                    if (session != Session)
                        return;
                    // A withdrawn question can never be answered, so a story walk mustn't wait for it.
                    if (RequestErrors.IsWithdrawn(e))
                        _game.Run?.MarkWithdrawn(session.Current.Id);
                    _tools.ShowStatus(RequestErrors.IsWithdrawn(e) ? RequestErrors.WithdrawnText
                        : e is NoRevealChargesException ? NoRevealLeftText
                        : RequestErrors.Describe(e, failureText));
                    Render();
                });
        }

        /// <summary>Says once that the open crate's secret skill was earned: a Reveal charge.</summary>
        void AnnounceSkill()
        {
            if (Session.IsCurrentAnswered && _game.Run != null && _game.Run.AnnounceSkill(Session.Current.Id))
                _tools.ShowStatus(SkillEarnedText, skill: true);
        }

        /// <summary>Next: on along a campaign's path, to the search in freeflow, else back to the board.</summary>
        void GoOn()
        {
            if (!CanMoveOn || Session.IsBusy)
                return;
            if (_game.IsFreeflow)
                NextQuestionRequested?.Invoke();
            else if (_campaign.ContinueOffer is { } next)
                _campaign.GoThrough(next);
            else
                LeaveRequested?.Invoke();
        }

        // ---------- keys ----------

        /// <summary>The question's keys, while no modal is open.</summary>
        public void HandleKeys()
        {
            if (Session == null)
                return;
            // Enter or Space while the question is still typing shows it all at once.
            if (_text.IsTyping && Keys.Next)
                _text.CompleteTyping();
            else if (_campaign.HandleGameKeys())
                return;
            else if (Keys.Pressed(Key.F))
                Eliminate();
            else if (Keys.Pressed(Key.G))
                GiveUp();
            else if (Keys.Pressed(Key.H))
                Reveal();
            else if (Keys.Pressed(Key.Q))
                ShowTab(ShownTab == Tab.Debrief ? Tab.Question : Tab.Debrief);
            else if (Keys.Pressed(Key.Tab))
                // Gives the room to the other side: the question to read, or the cards to choose from.
                _split.Toggle();
            else if (Keys.Next)
                GoOn();
            else if (Keys.Digit(_cards.Count) is var digit and >= 0)
                PressCard(digit);
        }

        /// <summary>A revealed, tried or picked card's key turns it over; any other's picks it.</summary>
        void PressCard(int index)
        {
            if (Session.IsRevealed || Session.IsTried(index) || Session.IsPicked(index))
                _cards.Toggle(index);
            else
                Pick(index);
        }
    }
}
