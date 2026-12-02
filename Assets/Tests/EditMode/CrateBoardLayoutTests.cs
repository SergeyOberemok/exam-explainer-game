using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ExamCards.Exam.Tests
{
    public class CrateBoardLayoutTests
    {
        static List<Question> Questions(int count, int difficulty = 0) => Enumerable.Range(0, count)
            .Select(i => new Question
            {
                Id = "question-" + i,
                Text = "text",
                Tools = ExamSessionTests.MakeTools(),
                Difficulty = difficulty,
            })
            .ToList();

        static string Describe(CrateBoardLayout layout) => string.Join(" ",
            layout.Crates.Select(c => CrateBoardLayout.Coordinate(c.Column, c.Row) + ":" + c.Look));

        [Test]
        public void GridSize_ReferenceBoard_Is16By8()
        {
            Assert.AreEqual((16, 8), CrateBoardLayout.GridSize(24, 1212f / 926f));
            Assert.AreEqual((16, 8), CrateBoardLayout.GridSize(24, CrateBoardLayout.DefaultAreaAspect));
        }

        [Test]
        public void GridSize_WiderArea_HasMoreColumns()
        {
            var (columns, rows) = CrateBoardLayout.GridSize(24, 1.92f);

            Assert.AreEqual((21, 7), (columns, rows));
        }

        [TestCase(0f)]
        [TestCase(-1f)]
        [TestCase(float.NaN)]
        [TestCase(float.PositiveInfinity)]
        public void GridSize_UnknownAspect_UsesTheDesigns(float aspect)
        {
            Assert.AreEqual((16, 8), CrateBoardLayout.GridSize(24, aspect));
        }

        [Test]
        public void Compute_PlacesEveryQuestionOnItsOwnCell(
            [Values(1, 3, 24, 50, 96, 200)] int count,
            [Values(0.05f, 0.6f, 1.31f, 2.2f, 20f)] float aspect)
        {
            var layout = CrateBoardLayout.Compute(Questions(count), aspect);

            Assert.AreEqual(count, layout.Crates.Count);
            var cells = new HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                var crate = layout.Crates[i];
                Assert.That(crate.Column, Is.InRange(0, layout.Columns - 1));
                Assert.That(crate.Row, Is.InRange(0, layout.Rows - 1));
                Assert.IsTrue(cells.Add(crate.Row * layout.Columns + crate.Column), "Two crates share a cell.");
                Assert.AreEqual(i, layout.CrateAt(crate.Column, crate.Row));
            }
        }

        [Test]
        public void Compute_ReferenceBoard_KeepsCratesApartInReadingOrder()
        {
            var layout = CrateBoardLayout.Compute(Questions(24), CrateBoardLayout.DefaultAreaAspect);

            for (var i = 0; i < layout.Crates.Count; i++)
            {
                var a = layout.Crates[i];
                if (i > 0)
                {
                    var before = layout.Crates[i - 1];
                    Assert.Greater(a.Row * layout.Columns + a.Column, before.Row * layout.Columns + before.Column);
                }
                foreach (var b in layout.Crates.Skip(i + 1))
                {
                    Assert.IsFalse(System.Math.Abs(a.Column - b.Column) <= 1 && System.Math.Abs(a.Row - b.Row) <= 1,
                        "Two crates are neighbours.");
                }
            }
            Assert.AreEqual(8, layout.Crates.Select(c => c.Row).Distinct().Count());
        }

        [Test]
        public void Compute_SameQuestions_SameBoard()
        {
            var first = CrateBoardLayout.Compute(Questions(24), 1.31f);
            var second = CrateBoardLayout.Compute(Questions(24), 1.31f);

            Assert.AreEqual(Describe(first), Describe(second));
        }

        [Test]
        public void Compute_IsPinned_SoABoardDoesNotDependOnTheRuntime()
        {
            var layout = CrateBoardLayout.Compute(Questions(24), CrateBoardLayout.DefaultAreaAspect);

            Assert.AreEqual(
                "B1:Sealed G1:Sealed L1:Sealed D2:Bonus J2:Sealed O2:Sealed B3:Sealed F3:Sealed L3:Sealed "
                + "D4:Sealed J4:Bonus P4:Sealed A5:Sealed H5:Sealed L5:Sealed E6:Sealed J6:Bonus N6:Sealed "
                + "B7:Sealed G7:Sealed L7:Sealed D8:Sealed J8:Sealed P8:Sealed",
                Describe(layout));
        }

        [Test]
        public void Compute_OtherQuestions_OtherBoard()
        {
            var other = Questions(24);
            foreach (var question in other)
                question.Id += "-other";

            Assert.AreNotEqual(Describe(CrateBoardLayout.Compute(Questions(24), 1.31f)),
                Describe(CrateBoardLayout.Compute(other, 1.31f)));
        }

        [TestCase(0, CrateLook.Sealed)]
        [TestCase(1, CrateLook.Crate)]
        [TestCase(2, CrateLook.Sealed)]
        [TestCase(3, CrateLook.Target)]
        public void Compute_LookFollowsDifficulty_ExceptForBonusCrates(int difficulty, CrateLook look)
        {
            var layout = CrateBoardLayout.Compute(Questions(24, difficulty), 1.31f);

            Assert.AreEqual(3, layout.Crates.Count(c => c.Look == CrateLook.Bonus));
            Assert.AreEqual(21, layout.Crates.Count(c => c.Look == look));
        }

        [Test]
        public void Compute_FewQuestions_HaveNoBonusCrate()
        {
            var layout = CrateBoardLayout.Compute(Questions(3, 1), 1.31f);

            Assert.IsTrue(layout.Crates.All(c => c.Look == CrateLook.Crate));
        }

        [Test]
        public void Compute_NoQuestions_IsAnEmptyBoard()
        {
            var layout = CrateBoardLayout.Compute(Questions(0), 1.31f);

            Assert.AreEqual(0, layout.Crates.Count);
            Assert.AreEqual(-1, layout.CrateAt(0, 0));
        }

        [TestCase(0, 0, "A1")]
        [TestCase(15, 7, "P8")]
        [TestCase(25, 0, "Z1")]
        [TestCase(26, 0, "AA1")]
        [TestCase(27, 11, "AB12")]
        public void Coordinate_NamesTheCell(int column, int row, string name)
        {
            Assert.AreEqual(name, CrateBoardLayout.Coordinate(column, row));
        }

        [TestCase(0f, 0f, 0, 0)]
        [TestCase(1599.9f, 799.9f, 15, 7)]
        [TestCase(100f, 99.9f, 1, 0)]
        [TestCase(99.9f, 100f, 0, 1)]
        public void TryGetCell_FindsTheCellUnderAPoint(float x, float y, int column, int row)
        {
            var layout = CrateBoardLayout.Compute(Questions(24), CrateBoardLayout.DefaultAreaAspect);

            Assert.IsTrue(layout.TryGetCell(x, y, 1600, 800, out var c, out var r));
            Assert.AreEqual((column, row), (c, r));
        }

        [TestCase(-0.1f, 10f)]
        [TestCase(10f, -0.1f)]
        [TestCase(1600f, 10f)]
        [TestCase(10f, 800f)]
        public void TryGetCell_OutsideTheArea_IsNoCell(float x, float y)
        {
            var layout = CrateBoardLayout.Compute(Questions(24), CrateBoardLayout.DefaultAreaAspect);

            Assert.IsFalse(layout.TryGetCell(x, y, 1600, 800, out _, out _));
        }
    }
}
