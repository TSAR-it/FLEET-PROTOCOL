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
        private static readonly Color Radar = new Color32(172, 164, 255, 255);
        private static readonly Color Destruction = new Color32(255, 103, 83, 255);
        private readonly List<(SimulationVector Position, bool Destroyed, float Time)> exits =
            new List<(SimulationVector, bool, float)>();
        private readonly List<(BattleContact Contact, int Tick)> recent =
            new List<(BattleContact, int)>();
        private BattleSimulation battle;
        private readonly TacticalArt art = new TacticalArt();

        public FlagshipRefit Refit => art.Refit;

        public string HullName(int shipId) => art.NameOf(shipId);

        public CombatObservation Observation { get; set; }

        public RangePlot()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
        }

        public void Reset(BattleSimulation simulation)
        {
            battle = simulation;
            recent.Clear();
            exits.Clear();
            Observation = null;
        }

        public void ShowContact(BattleContact contact)
        {
            recent.RemoveAll(mark => battle.Tick - mark.Tick >= 24);
            recent.Add((contact, battle.Tick));
        }

        public bool AnimatingExits => exits.Count > 0;

        public void ShowExit(SimulationVector position, bool destroyed)
        {
            exits.Add((position, destroyed, Time.unscaledTime));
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

            if (Observation != null)
            {
                painter.strokeColor = Blue;
                painter.BeginPath();
                painter.Arc(
                    Project(SkirmishScenario.WarpZone(SkirmishScenario.Blue)),
                    SkirmishScenario.WarpZoneRadius * scale,
                    0,
                    360
                );
                painter.Stroke();
                foreach (RadarContact contact in Observation.Radar)
                {
                    Vector2 position = Project(contact.Position);
                    Color uncertainty = Radar;
                    uncertainty.a = 0.42f;
                    Ring(painter, position, contact.Uncertainty * scale, uncertainty);
                    painter.lineWidth = 1.6f;
                    painter.strokeColor = Radar;
                    painter.BeginPath();
                    painter.MoveTo(position + Vector2.up * 5);
                    painter.LineTo(position + Vector2.right * 5);
                    painter.LineTo(position + Vector2.down * 5);
                    painter.LineTo(position + Vector2.left * 5);
                    painter.ClosePath();
                    painter.Stroke();
                }
                foreach (ObservedWarp warp in Observation.Warp)
                {
                    if (!warp.Departed)
                        Ring(painter, Project(warp.Position), 14 + warp.Charge * 10, Radar);
                }
                foreach (VisibleShip enemy in Observation.Enemies)
                {
                    Vector2 position = Project(enemy.Position);
                    if (enemy.Level == VisualLevel.Bearing)
                    {
                        if (art.Bearing != null)
                            TacticalArt.DrawImage(
                                context,
                                art.Bearing,
                                position,
                                18,
                                Vector2.up * -1
                            );
                        else
                            Ring(painter, position, 5, Amber);
                    }
                    else if (
                        enemy.Level == VisualLevel.Detailed
                        && enemy.Id.HasValue
                        && art.DrawHull(
                            context,
                            enemy.Id.Value,
                            position,
                            enemy.Heading,
                            Mathf.Max(37, enemy.Radius * scale * 4.1f)
                        )
                    )
                    {
                        Ring(painter, position, Mathf.Max(11, enemy.Radius * scale * 1.2f), Amber);
                    }
                    else
                    {
                        Ring(painter, position, Mathf.Max(11, enemy.Radius * scale * 1.2f), Amber);
                        DrawShip(
                            painter,
                            position,
                            SimulationVector.Zero,
                            enemy.Heading,
                            enemy.Radius * 0.7f,
                            Amber,
                            scale
                        );
                    }
                }
            }

            foreach (ShipBody ship in Observation?.OwnShips ?? battle.Ships)
            {
                Vector2 position = Project(ship.Motion.Position);
                Color color = ship.Fleet == SkirmishScenario.Blue ? Blue : Amber;
                if (
                    Observation != null
                    && art.DrawHull(
                        context,
                        ship.Id,
                        position,
                        ship.Motion.Heading,
                        Mathf.Max(37, ship.Radius * scale * 4.1f)
                    )
                )
                {
                    Ring(painter, position, Mathf.Max(11, ship.Radius * scale * 1.2f), color);
                    DrawVelocity(painter, position, ship.Motion.Velocity, color, scale);
                }
                else
                    DrawShip(
                        painter,
                        position,
                        ship.Motion.Velocity,
                        ship.Motion.Heading,
                        ship.Radius,
                        color,
                        scale
                    );
            }

            painter.lineWidth = 2;
            if (Observation != null)
            {
                foreach (VisibleProjectile projectile in Observation.Projectiles)
                    DrawProjectile(projectile.Position, projectile.Velocity);
            }
            else
            {
                foreach (Projectile projectile in battle.Projectiles)
                    DrawProjectile(projectile.Position, projectile.Velocity);
            }

            void DrawProjectile(SimulationVector position, SimulationVector velocity)
            {
                Vector2 tip = Project(position);
                Vector2 tail = Project(position - velocity * 0.045f);
                Line(painter, tail, tip, Shot);
            }

            const float exitDuration = 1.4f;
            float time = Time.unscaledTime;
            exits.RemoveAll(mark => time - mark.Time >= exitDuration);
            foreach (var mark in exits)
            {
                float progress = (time - mark.Time) / exitDuration;
                Color color = mark.Destroyed ? Destruction : Radar;
                color.a = 1 - progress;
                Vector2 position = Project(mark.Position);
                Ring(painter, position, 8 + progress * 35, color);
                if (mark.Destroyed)
                {
                    Line(
                        painter,
                        position - new Vector2(6, 6),
                        position + new Vector2(6, 6),
                        color
                    );
                    Line(
                        painter,
                        position - new Vector2(-6, 6),
                        position + new Vector2(-6, 6),
                        color
                    );
                }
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

        private static void DrawShip(
            Painter2D painter,
            Vector2 center,
            SimulationVector motion,
            float heading,
            float hullRadius,
            Color color,
            float scale
        )
        {
            var direction = new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));
            var wing = new Vector2(-direction.y, direction.x);
            float radius = Mathf.Max(7, hullRadius * scale);
            DrawVelocity(painter, center, motion, color, scale);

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

        private static void Ring(Painter2D painter, Vector2 center, float radius, Color color)
        {
            painter.lineWidth = 1;
            painter.strokeColor = color;
            painter.BeginPath();
            painter.Arc(center, radius, 0, 360);
            painter.Stroke();
        }

        private static void DrawVelocity(
            Painter2D painter,
            Vector2 center,
            SimulationVector motion,
            Color color,
            float scale
        )
        {
            if (motion == SimulationVector.Zero)
                return;
            var velocity = new Vector2(motion.X, -motion.Y);
            color.a = 0.48f;
            painter.lineWidth = 1;
            Line(painter, center, center + velocity * scale * 1.7f, color);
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
