using UnityEngine;
using UnityEngine.UIElements;

namespace ScenarioEngine.Editor
{
    internal enum ScenarioLinkIconShape
    {
        Outgoing,
        Incoming,
        Nested,
        Choice,
        IfTrue,
        IfFalse,
    }

    /// <summary>
    /// Line icon for a Links tab row, drawn in the element's USS color. Also adds a
    /// <c>scenario-editor__link-icon--shape</c> class with the shape name in lower case, like <c>--iftrue</c>.
    /// </summary>
    internal sealed class ScenarioLinkIcon : VisualElement
    {
        // Points are on a 16x16 grid and scaled to the element's size.
        private const float GridSize = 16f;

        private readonly ScenarioLinkIconShape _shape;

        internal ScenarioLinkIcon(ScenarioLinkIconShape shape)
        {
            _shape = shape;
            AddToClassList("scenario-editor__link-icon");
            AddToClassList("scenario-editor__link-icon--" + shape.ToString().ToLowerInvariant());
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        private void Draw(MeshGenerationContext context)
        {
            Painter2D painter = context.painter2D;
            Color color = resolvedStyle.color;
            painter.strokeColor = color;
            painter.fillColor = color;
            painter.lineWidth = 1.5f;
            painter.lineCap = LineCap.Round;
            painter.lineJoin = LineJoin.Round;
            float scale = Mathf.Min(contentRect.width, contentRect.height) / GridSize;

            switch (_shape)
            {
                case ScenarioLinkIconShape.Outgoing:
                    Stroke(painter, scale, false, new Vector2(2f, 8f), new Vector2(14f, 8f));
                    Stroke(painter, scale, false, new Vector2(10f, 4f), new Vector2(14f, 8f), new Vector2(10f, 12f));
                    break;
                case ScenarioLinkIconShape.Incoming:
                    Stroke(painter, scale, false, new Vector2(14f, 8f), new Vector2(2f, 8f));
                    Stroke(painter, scale, false, new Vector2(6f, 4f), new Vector2(2f, 8f), new Vector2(6f, 12f));
                    break;
                case ScenarioLinkIconShape.Nested:
                    Stroke(painter, scale, true, new Vector2(2f, 3f), new Vector2(14f, 3f), new Vector2(14f, 13f), new Vector2(2f, 13f));
                    Fill(painter, scale, new Vector2(6f, 6f), new Vector2(10f, 6f), new Vector2(10f, 10f), new Vector2(6f, 10f));
                    break;
                case ScenarioLinkIconShape.Choice:
                    Stroke(painter, scale, false, new Vector2(8f, 14f), new Vector2(8f, 8f));
                    Stroke(painter, scale, false, new Vector2(3f, 3f), new Vector2(8f, 8f), new Vector2(13f, 3f));
                    break;
                case ScenarioLinkIconShape.IfTrue:
                    Stroke(painter, scale, false, new Vector2(3f, 8.5f), new Vector2(6.5f, 12f), new Vector2(13f, 4f));
                    break;
                case ScenarioLinkIconShape.IfFalse:
                    Stroke(painter, scale, false, new Vector2(4f, 4f), new Vector2(12f, 12f));
                    Stroke(painter, scale, false, new Vector2(12f, 4f), new Vector2(4f, 12f));
                    break;
            }
        }

        private static void Stroke(Painter2D painter, float scale, bool closed, params Vector2[] points)
        {
            TracePath(painter, scale, points);
            if (closed) painter.ClosePath();
            painter.Stroke();
        }

        private static void Fill(Painter2D painter, float scale, params Vector2[] points)
        {
            TracePath(painter, scale, points);
            painter.ClosePath();
            painter.Fill();
        }

        private static void TracePath(Painter2D painter, float scale, Vector2[] points)
        {
            painter.BeginPath();
            painter.MoveTo(points[0] * scale);
            for (int pointIndex = 1; pointIndex < points.Length; pointIndex++) painter.LineTo(points[pointIndex] * scale);
        }
    }
}