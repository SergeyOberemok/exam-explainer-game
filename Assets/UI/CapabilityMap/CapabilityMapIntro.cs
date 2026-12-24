using System;
using System.Collections.Generic;
using ExamCards.Exam;
using UnityEngine.UIElements;

namespace ExamCards.UI
{
    /// <summary>The capability map's opening animation. The motion itself is USS transitions.</summary>
    sealed class CapabilityMapIntro
    {
        const string IntroClass = "capmap__intro";
        const string IntroFadeClass = "capmap__intro-fade";
        // The opening: the layers fade in first, then each ring after the one inside it.
        const long IntroLayersMs = 30;
        const long IntroFirstRingMs = 40;
        const long IntroRingStepMs = 70;

        readonly VisualElement _canvas;
        readonly VisualElement _edges;
        readonly VisualElement _layers;
        readonly VisualElement _ring;

        // Bumped by each opening, so a later one drops the earlier one's steps.
        int _generation;

        public CapabilityMapIntro(VisualElement canvas, VisualElement edges, VisualElement layers, VisualElement cursorRing)
        {
            _canvas = canvas;
            _edges = edges;
            _layers = layers;
            _ring = cursorRing;
        }

        /// <summary>Drops the steps still to come: their boxes are gone.</summary>
        public void Cancel() => _generation++;

        /// <summary>
        /// The map opening: every box and layer drops out of sight at once (the intro classes have no transition), then
        /// the branches fade in and the boxes grow in ring by ring, from the centre outwards, as each class comes off and
        /// the boxes' own transition runs (<c>PickOne.uss</c>). Only opacity and scale change, so nothing moves.
        /// </summary>
        public void Play(IReadOnlyDictionary<string, VisualElement> nodes)
        {
            var generation = ++_generation;
            _edges.AddToClassList(IntroFadeClass);
            _layers.AddToClassList(IntroFadeClass);
            _ring.AddToClassList(IntroFadeClass);
            var rings = new List<VisualElement>[4];
            for (var r = 0; r < rings.Length; r++)
                rings[r] = new List<VisualElement>();
            foreach (var (id, node) in nodes)
            {
                node.AddToClassList(IntroClass);
                rings[RingOf(id)].Add(node);
            }
            _canvas.schedule.Execute(() =>
            {
                if (generation != _generation)
                    return;
                _edges.RemoveFromClassList(IntroFadeClass);
                _layers.RemoveFromClassList(IntroFadeClass);
                _ring.RemoveFromClassList(IntroFadeClass);
            }).StartingIn(IntroLayersMs);
            for (var r = 0; r < rings.Length; r++)
            {
                var ring = rings[r];
                _canvas.schedule.Execute(() =>
                {
                    if (generation != _generation)
                        return;
                    foreach (var node in ring)
                        node.RemoveFromClassList(IntroClass);
                }).StartingIn(IntroFirstRingMs + r * IntroRingStepMs);
            }
        }

        /// <summary>0 for the root, then domains, capabilities and problems.</summary>
        static int RingOf(string id) =>
            id == RadialMapLayout.RootId ? 0
            : id.StartsWith("d:", StringComparison.Ordinal) ? 1
            : id.StartsWith("c:", StringComparison.Ordinal) ? 2
            : 3;
    }
}
