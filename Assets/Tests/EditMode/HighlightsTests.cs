using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ExamCards.Exam.Api;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    /// <summary>
    /// A question's keywords: found by the backend's rule (<c>api/text.py</c> <c>find_spans</c>), shown bold as rich text
    /// whose exam text stays literal, and only the context ones until the session reveals the key.
    /// </summary>
    public class HighlightsTests
    {
        SynchronizationContext _savedContext;

        [SetUp]
        public void ClearSynchronizationContext()
        {
            _savedContext = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
        }

        [TearDown]
        public void RestoreSynchronizationContext() => SynchronizationContext.SetSynchronizationContext(_savedContext);

        static T Run<T>(Task<T> task) => task.GetAwaiter().GetResult();

        static string[] Matched(string text, params string[] phrases) =>
            HighlightSpans.Find(text, phrases).Select(s => text.Substring(s.Start, s.Length)).ToArray();

        // ---------- the matching rule ----------

        [Test]
        public void Find_IgnoresCase_AndAnyWhitespaceBetweenWords()
        {
            CollectionAssert.AreEqual(new[] { "Session\n  Token", "session token" },
                Matched("The Session\n  Token expired; a new session token arrives.", "session token"));
        }

        [Test]
        public void Find_MatchesOnlyAtWordBoundaries()
        {
            CollectionAssert.IsEmpty(Matched("a subagents run", "agent"));
            CollectionAssert.IsEmpty(Matched("set tool_choice_x", "tool_choice"));
            CollectionAssert.AreEqual(new[] { "tool_choice" }, Matched("set tool_choice to any", "tool_choice"));
            CollectionAssert.AreEqual(new[] { "71%" }, Matched("only 71% pass", "71%"));
            CollectionAssert.AreEqual(new[] { "401" }, Matched("return 401.", "401"));
            CollectionAssert.IsEmpty(Matched("return 4015.", "401"));
        }

        [Test]
        public void Find_TakesLongerPhrasesFirst_AndSkipsOverlaps()
        {
            var text = "the expired session token and the session";
            var spans = HighlightSpans.Find(text, new[] { "session", "expired session token", "token and" });

            CollectionAssert.AreEqual(new[] { "expired session token", "session" },
                spans.Select(s => text.Substring(s.Start, s.Length)).ToArray());
            Assert.Less(spans[0].Start, spans[1].Start);
        }

        [Test]
        public void Find_IgnoresEmptyAndRepeatedPhrases()
        {
            CollectionAssert.AreEqual(new[] { "key" }, Matched("the key", "", "  ", null, "key", " key "));
            CollectionAssert.IsEmpty(HighlightSpans.Find(null, new[] { "key" }));
            CollectionAssert.IsEmpty(HighlightSpans.Find("text", null));
        }

        [Test]
        public void Find_EscapesRegexCharacters()
        {
            CollectionAssert.AreEqual(new[] { "--max-turns" }, Matched("pass --max-turns (n)", "--max-turns"));
            CollectionAssert.AreEqual(new[] { "(n)" }, Matched("pass (n) here", "(n)"));
        }

        // ---------- the markup ----------

        static string Bold(string text, params string[] phrases) =>
            HighlightMarkup.Build(text, HighlightSpans.Find(text, phrases));

        [Test]
        public void Build_WrapsEveryRunInNoParse_AndTheKeywordsInBold()
        {
            Assert.AreEqual("<noparse>The </noparse><b><noparse>API key</noparse></b><noparse> leaks.</noparse>",
                Bold("The API key leaks.", "api key"));
            Assert.AreEqual("<b><noparse>key</noparse></b>", Bold("key", "key"));
            Assert.AreEqual("<noparse>plain</noparse>", Bold("plain"));
            Assert.AreEqual(string.Empty, Bold(null, "key"));
        }

        [Test]
        public void Build_MarksInsteadOfBold_WhenAsked()
        {
            var text = "The API key leaks.";
            Assert.AreEqual(
                $"<noparse>The </noparse><mark={HighlightMarkup.MarkColor}><noparse>API key</noparse></mark><noparse> leaks.</noparse>",
                HighlightMarkup.Build(text, HighlightSpans.Find(text, new[] { "API key" }), style: HighlightStyle.Mark));
        }

        [Test]
        public void Build_KeepsTagsInTheTextLiteral()
        {
            Assert.AreEqual("<noparse>Wrap it in <example> tags</noparse>", Bold("Wrap it in <example> tags"));
            // A literal end of the block is broken after its '<', so it can't close the block early.
            Assert.AreEqual("<noparse>a <</noparse><noparse>/noparse> b</noparse>", Bold("a </noparse> b"));
        }

        [Test]
        public void Build_CutsAtTheVisibleLength_WithBalancedTags()
        {
            var text = "The API key leaks.";
            var spans = HighlightSpans.Find(text, new[] { "API key" });

            Assert.AreEqual(string.Empty, HighlightMarkup.Build(text, spans, 0));
            Assert.AreEqual("<noparse>The </noparse>", HighlightMarkup.Build(text, spans, 4));
            Assert.AreEqual("<noparse>The </noparse><b><noparse>AP</noparse></b>", HighlightMarkup.Build(text, spans, 6));
            Assert.AreEqual("<noparse>The </noparse><b><noparse>API key</noparse></b>", HighlightMarkup.Build(text, spans, 11));
            Assert.AreEqual(Bold(text, "API key"), HighlightMarkup.Build(text, spans, 999));
        }

        // ---------- the wire ----------

        [Test]
        public void Mapper_ReadsOnlyAnExactFullScopeAsTheKey()
        {
            var dto = new GameHighlightsDto { question_id = "q", phrases = new[] { "a b" } };
            Assert.AreEqual(HighlightScope.Context, GameQuestionMapper.ToHighlights(dto, "q").Scope);
            dto.scope = "FULL";
            Assert.AreEqual(HighlightScope.Context, GameQuestionMapper.ToHighlights(dto, "q").Scope);
            dto.scope = "full";
            Assert.AreEqual(HighlightScope.Full, GameQuestionMapper.ToHighlights(dto, "q").Scope);
        }

        [Test]
        public void Mapper_DropsEmptyAndRepeatedPhrases_AndRejectsAnotherQuestion()
        {
            var dto = new GameHighlightsDto { question_id = "q", phrases = new[] { " a b ", "", null, "A B", "c" } };
            CollectionAssert.AreEqual(new[] { "a b", "c" }, GameQuestionMapper.ToHighlights(dto, "q").Phrases);
            Assert.Throws<FormatException>(() => GameQuestionMapper.ToHighlights(dto, "other"));
            Assert.Throws<FormatException>(() => GameQuestionMapper.ToHighlights(null, "q"));
        }

        // ---------- the session ----------

        static KeyedQuestion Keyed()
        {
            var keyed = ExamSessionTests.MakeQuestion(1);
            keyed.Highlights = new[] { "context word", "answer word" };
            keyed.ContextHighlights = new[] { "context word" };
            return keyed;
        }

        [Test]
        public void Session_ShowsContextBeforeScoring_AndFullOnceRevealed()
        {
            var session = new ExamSession(new LocalExamRound(new[] { Keyed() }));
            Assert.IsTrue(session.ShownHighlights.IsEmpty);
            Assert.IsTrue(session.NeedsHighlights);

            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            CollectionAssert.AreEqual(new[] { "context word" }, session.ShownHighlights.Phrases);
            Assert.IsFalse(session.NeedsHighlights);
            Assert.IsFalse(Run(session.LoadHighlightsAsync()));

            Run(session.AnswerAsync(0));
            // Scored and revealed, but the full list isn't loaded yet: the context still shows.
            Assert.IsTrue(session.NeedsHighlights);
            CollectionAssert.AreEqual(new[] { "context word" }, session.ShownHighlights.Phrases);

            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            Assert.AreEqual(HighlightScope.Full, session.ShownHighlights.Scope);
            CollectionAssert.AreEqual(new[] { "context word", "answer word" }, session.ShownHighlights.Phrases);
        }

        [Test]
        public void Session_WhileExploring_NeverShowsTheFullList()
        {
            var session = new ExamSession(new LocalExamRound(new[] { Keyed() }), BoardMode.Explore);
            Run(session.AnswerAsync(0));
            Assert.IsTrue(session.IsExploring);

            // The round scored it, so it answers with every keyword: a context request discards them.
            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            Assert.IsTrue(session.ShownHighlights.IsEmpty);

            session.GiveUp();
            Assert.IsTrue(session.IsRevealed);
            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            CollectionAssert.AreEqual(new[] { "context word", "answer word" }, session.ShownHighlights.Phrases);
        }

        [Test]
        public void Session_ContextLoadedBeforeAnswering_StaysWhileExploring()
        {
            var session = new ExamSession(new LocalExamRound(new[] { Keyed() }), BoardMode.Explore);
            Run(session.LoadHighlightsAsync());
            Run(session.AnswerAsync(0));

            Assert.IsTrue(session.IsExploring);
            Assert.IsFalse(session.NeedsHighlights);
            CollectionAssert.AreEqual(new[] { "context word" }, session.ShownHighlights.Phrases);
        }

        [Test]
        public void Session_AFailure_StoresNothing_SoALaterLoadTriesAgain()
        {
            var round = new FlakyHighlightsRound(new LocalExamRound(new[] { Keyed() }));
            var session = new ExamSession(round);

            Assert.Throws<InvalidOperationException>(() => Run(session.LoadHighlightsAsync()));
            Assert.IsTrue(session.NeedsHighlights);
            Assert.IsTrue(session.ShownHighlights.IsEmpty);

            round.Fail = false;
            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            CollectionAssert.AreEqual(new[] { "context word" }, session.ShownHighlights.Phrases);
        }

        [Test]
        public void RoundWithoutHighlights_ShowsNone()
        {
            var round = new FlakyHighlightsRound(new LocalExamRound(new[] { Keyed() })) { Fail = false, Silent = true };
            var session = new ExamSession(round);

            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            Assert.IsTrue(session.ShownHighlights.IsEmpty);
        }

        [Test]
        public void BoardCrate_LoadsItsHighlightsThroughTheRun()
        {
            var run = Run(BoardRun.LoadAsync(new LocalExamRound(new[] { Keyed() }), 1));
            var session = run.Open(0);

            Assert.IsTrue(Run(session.LoadHighlightsAsync()));
            CollectionAssert.AreEqual(new[] { "context word" }, session.ShownHighlights.Phrases);
        }

        /// <summary>A round whose highlights fail (or, silent, aren't there) and that otherwise plays as its inner one.</summary>
        sealed class FlakyHighlightsRound : IExamRound
        {
            readonly IExamRound _inner;

            public FlakyHighlightsRound(IExamRound inner) => _inner = inner;

            public bool Fail { get; set; } = true;
            public bool Silent { get; set; }

            public IReadOnlyList<Question> Questions => _inner.Questions;
            public int FiftyFiftyCharges => _inner.FiftyFiftyCharges;
            public bool HasMore => _inner.HasMore;

            public Task<AnswerReview> SubmitAnswerAsync(string questionId, int answerIndex,
                CancellationToken cancellationToken = default) =>
                _inner.SubmitAnswerAsync(questionId, answerIndex, cancellationToken);

            public Task<FiftyFiftyResult> EliminateAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.EliminateAsync(questionId, cancellationToken);

            public Task<Question> AddQuestionAsync(string questionId, CancellationToken cancellationToken = default) =>
                _inner.AddQuestionAsync(questionId, cancellationToken);

            public Task<IReadOnlyList<Question>> FetchMoreAsync(CancellationToken cancellationToken = default) =>
                _inner.FetchMoreAsync(cancellationToken);

            public Task<QuestionHighlights> GetHighlightsAsync(string questionId,
                CancellationToken cancellationToken = default)
            {
                if (Fail)
                    throw new InvalidOperationException("The server is down.");
                return Silent
                    ? Task.FromResult(QuestionHighlights.Empty(questionId))
                    : _inner.GetHighlightsAsync(questionId, cancellationToken);
            }
        }
    }
}
