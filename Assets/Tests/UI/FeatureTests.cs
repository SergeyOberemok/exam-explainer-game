using System;
using System.IO;
using System.Linq;
using ExamCards.Exam;
using ExamCards.Exam.Api;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace ExamCards.UI.Tests
{
    /// <summary>
    /// The features against the real PickOne.uxml: an element renamed or dropped there fails here, by feature, instead
    /// of when the screen opens.
    /// </summary>
    public class FeatureTests
    {
        const string Folder = "Assets/UI/PickOne/";

        VisualElement _root;
        GameContext _game;
        BoardSaves _saves;
        string _savesFolder;

        [SetUp]
        public void SetUp()
        {
            _root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Folder + "PickOne.uxml").CloneTree();
            _game = new GameContext();
            _savesFolder = Path.Combine(Path.GetTempPath(), "examcards-ui-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_savesFolder);
            _saves = new BoardSaves(_game,
                new BoardProgressStore(Path.Combine(_savesFolder, BoardProgressStore.FileName)));
        }

        [TearDown]
        public void TearDown() => Directory.Delete(_savesFolder, true);

        /// <summary>Every modal starts closed in the UXML, and Close on a closed one is harmless.</summary>
        [Test]
        public void Modals_FindTheirElements_AndStartClosed()
        {
            var campaign = new CampaignFeature(_root, _game);
            var map = new QuestionMapFeature(_root, _game);
            var server = new ServerFeature(_root, _game);
            var learned = new LearnedFeature(_root, _game);
            var capabilityMap = new CapabilityMapFeature(_root, _game, _saves, ExamKind.Architect);
            var modals = new IModal[]
            {
                campaign, map, server, learned, new AnswerInfoFeature(_root, _game),
                new SettingsFeature(_root, _game, server, learned), new FlagFeature(_root, _game),
                new LegendFeature(_root, _game), new QuestsFeature(_root, _game, _saves),
                new NewBoardFeature(_root, _game), new SearchFeature(_root, _game), capabilityMap.DomainPanel,
            };
            foreach (var modal in modals)
            {
                Assert.IsFalse(modal.IsOpen, modal.GetType().Name);
                modal.Close();
                Assert.IsFalse(modal.IsOpen, modal.GetType().Name);
                (modal as IDisposable)?.Dispose();
            }
            capabilityMap.Dispose();
        }

        [Test]
        public void ServerModal_Opens_ClosesTheOthers_AndCloses()
        {
            var server = new ServerFeature(_root, _game);
            var campaign = new CampaignFeature(_root, _game);
            _game.Modals.Add(server);
            _game.Modals.Add(campaign);
            campaign.ShowPage();
            Assert.IsTrue(campaign.IsOpen);
            server.Open();
            Assert.IsTrue(server.IsOpen);
            Assert.IsFalse(campaign.IsOpen);
            server.Close();
            Assert.IsFalse(server.IsOpen);
        }

        QuestionFeature Question(ExamSession session)
        {
            _game.Session = session;
            _game.View = ScreenView.Question;
            var feature = new QuestionFeature(_root, _game, new CampaignFeature(_root, _game),
                new QuestionMapFeature(_root, _game), new AnswerInfoFeature(_root, _game),
                AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(Folder + "AnswerCard.uxml"));
            feature.Show(type: false);
            return feature;
        }

        static ExamSession Session(bool explores = false)
        {
            var question = new Question
            {
                Id = "q1",
                Text = "Which one works?",
                Tools = new[] { "First", "Second", "Third", "Fourth" }
                    .Select((text, i) => new AnswerTool { Index = i, Text = text }).ToArray(),
            };
            var review = new AnswerReview
            {
                CorrectIndex = 2,
                Review = new PromptReview
                {
                    Explanation = "Because the third works.",
                    Feedbacks = new[] { "No, the first.", "No, the second.", "Yes, the third.", "No, the fourth." },
                },
            };
            return new ExamSession(new LocalExamRound(new[] { new KeyedQuestion { Question = question, Review = review } }),
                explores ? BoardMode.Explore : BoardMode.Classic);
        }

        string AllText() => string.Join("\n", _root.Query<TextElement>().ToList().Select(element => element.text));

        [Test]
        public void Question_ShowsNothingOfTheKey_UntilItIsAnswered()
        {
            var session = Session();
            var feature = Question(session);
            Assert.AreEqual(4, _root.Q("cardsRow").childCount);
            StringAssert.Contains("Which one works?", AllText());
            StringAssert.DoesNotContain("Because the third works.", AllText());
            StringAssert.DoesNotContain("Yes, the third.", AllText());

            session.AnswerAsync(0).GetAwaiter().GetResult();
            feature.Render();
            StringAssert.Contains("Because the third works.", AllText());
            StringAssert.Contains("Yes, the third.", AllText());
            feature.Dispose();
        }

        [Test]
        public void Question_AWrongTryWhileExploring_ShowsOnlyThatCardsVerdict()
        {
            var session = Session(explores: true);
            var feature = Question(session);
            session.AnswerAsync(0).GetAwaiter().GetResult();
            feature.Render();

            Assert.IsTrue(session.IsExploring);
            StringAssert.DoesNotContain("Because the third works.", AllText());
            StringAssert.DoesNotContain("Yes, the third.", AllText());
            Assert.AreEqual(AnswerCardState.Wrong, AnswerCardsView.StateOf(session, 0));
            Assert.AreEqual(AnswerCardState.Interactive, AnswerCardsView.StateOf(session, 2));

            session.GiveUp();
            Assert.AreEqual(AnswerCardState.Correct, AnswerCardsView.StateOf(session, 2));
            Assert.AreEqual(AnswerCardState.Dimmed, AnswerCardsView.StateOf(session, 3));
            feature.Dispose();
        }
    }
}
