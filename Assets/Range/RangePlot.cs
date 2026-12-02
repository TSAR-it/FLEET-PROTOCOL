using System.Collections.Generic;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;
using SimulationVector = System.Numerics.Vector2;

namespace FleetProtocol.Range
{
    internal sealed class RangePlot : VisualElement
    {
        private static readonly Color Blue = new Color32(98, 212, 255, 255);
        private static readonly Color Amber = new Color32(255, 181, 107, 255);
        private static readonly Color Grid = new Color32(31, 51, 72, 255);
        private static readonly Color Axis = new Color32(53, 78, 105, 255);
        private static readonly Color Shot = new Color32(230, 244, 255, 255);
        private readonly List<(BattleContact Contact, int Tick)> recent =
            new List<(BattleContact, int)>();
        private BattleSimulation battle;

        public RangePlot()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Reset(BattleSimulation simulation)
        {
            battle = simulation;
            recent.Clear();
        }

        public void ShowContact(BattleContact contact)
        {
            recent.Add((contact, battle.Tick));
        }

        private void Draw(MeshGenerationContext context)
        {
            if (battle == null || contentRect.width < 1 || contentRect.height < 1)
                return;

            Painter2D painter = context.painter2D;
            Vector2 center = contentRect.center;
            float scale = Mathf.Min(contentRect.width / 112f, contentRect.height / 66f);
            Vector2 Project(SimulationVector point) =>
                center + new Vector2(point.X, -point.Y) * scale;

            painter.lineWidth = 1;
            for (float x = center.x % (8 * scale); x < contentRect.width; x += 8 * scale)
                Line(painter, new Vector2(x, 0), new Vector2(x, contentRect.height), Grid);
            for (float y = center.y % (8 * scale); y < contentRect.height; y += 8 * scale)
                Line(painter, new Vector2(0, y), new Vector2(contentRect.width, y), Grid);

            Line(painter, new Vector2(0, center.y), new Vector2(contentRect.width, center.y), Axis);
            Line(
                painter,
                new Vector2(center.x, 0),
                new Vector2(center.x, contentRect.height),
                Axis
            );

            foreach (ShipBody ship in battle.Ships)
                DrawShip(painter, ship, Project(ship.Motion.Position), scale);

            painter.lineWidth = 2;
            foreach (Projectile projectile in battle.Projectiles)
            {
                Vector2 tip = Project(projectile.Position);
                Vector2 tail = Project(projectile.Position - projectile.Velocity * 0.045f);
                Line(painter, tail, tip, Shot);
            }

            foreach (var mark in recent)
            {
                float progress = (battle.Tick - mark.Tick) / 24f;
                if (progress >= 1)
                    continue;

                Color flash = mark.Contact.Kind == ContactKind.ShipCollision ? Amber : Shot;
                flash.a = 1 - progress;
                painter.strokeColor = flash;
                painter.BeginPath();
                painter.Arc(Project(mark.Contact.Position), 6 + progress * 21, 0, 360);
                painter.Stroke();
            }
        }

        private static void DrawShip(Painter2D painter, ShipBody ship, Vector2 center, float scale)
        {
            Color color = ship.Fleet == 0 ? Blue : Amber;
            var direction = new Vector2(
                Mathf.Cos(ship.Motion.Heading),
                -Mathf.Sin(ship.Motion.Heading)
            );
            var wing = new Vector2(-direction.y, direction.x);
            float radius = Mathf.Max(7, ship.Radius * scale);
            var velocity = new Vector2(ship.Motion.Velocity.X, -ship.Motion.Velocity.Y);
            Color trail = color;
            trail.a = 0.48f;
            painter.lineWidth = 1;
            Line(painter, center, center + velocity * scale * 1.7f, trail);

            Color interior = color;
            interior.a = 0.21f;
            painter.fillColor = interior;
            painter.strokeColor = color;
            painter.lineWidth = 1.6f;
            painter.BeginPath();
            painter.MoveTo(center + direction * radius * 1.4f);
            painter.LineTo(center - direction * radius * 0.75f + wing * radius * 0.72f);
            painter.LineTo(center - direction * radius * 0.34f);
            painter.LineTo(center - direction * radius * 0.75f - wing * radius * 0.72f);
            painter.ClosePath();
            painter.Fill();
            painter.Stroke();
        }

        private static void Line(Painter2D painter, Vector2 start, Vector2 end, Color color)
        {
            painter.strokeColor = color;
            painter.BeginPath();
            painter.MoveTo(start);
            painter.LineTo(end);
            painter.Stroke();
        }
    }
}
