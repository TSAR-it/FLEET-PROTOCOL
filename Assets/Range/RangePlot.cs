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
        private readonly List<(BattleContact Contact, float Time)> recent =
            new List<(BattleContact, float)>();
        private BattleSimulation battle;
        private readonly TacticalArt art = new TacticalArt();
        private Vector2 cameraOffset;
        private float zoom = 1;
        private int cameraPointer = -1;
        private Vector2 previousPointer;

        private float BaseScale => Mathf.Min(contentRect.width / 112f, contentRect.height / 66f);

        public FlagshipRefit Refit => art.Refit;

        public string HullName(int shipId) =>
            shipId == SkirmishScenario.ConvoyId ? "Конвой"
            : shipId >= SkirmishScenario.FirstLandingCraftId
            && shipId < SkirmishScenario.FirstFleetShipId
                ? "Десантный аппарат"
            : art.NameOf(shipId);

        public CombatObservation Observation { get; set; }
        public IReadOnlyList<LandingSite> LandingSites { get; set; } =
            System.Array.Empty<LandingSite>();
        public bool DefendingSites { get; set; }

        public RangePlot()
        {
            generateVisualContent += Draw;
            RegisterCallback<PointerDownEvent>(evt =>
            {
                if (Observation == null || cameraPointer >= 0 || evt.button != 0)
                    return;
                cameraPointer = evt.pointerId;
                previousPointer = evt.localPosition;
                this.CapturePointer(cameraPointer);
                evt.StopPropagation();
            });
            RegisterCallback<PointerMoveEvent>(evt =>
            {
                if (evt.pointerId != cameraPointer)
                    return;
                Vector2 position = evt.localPosition;
                cameraOffset += position - previousPointer;
                previousPointer = position;
                MarkDirtyRepaint();
                evt.StopPropagation();
            });
            RegisterCallback<PointerUpEvent>(evt =>
            {
                if (evt.pointerId == cameraPointer)
                    this.ReleasePointer(cameraPointer);
            });
            RegisterCallback<PointerCancelEvent>(evt =>
            {
                if (evt.pointerId == cameraPointer)
                    this.ReleasePointer(cameraPointer);
            });
            RegisterCallback<PointerCaptureOutEvent>(evt =>
            {
                if (evt.pointerId == cameraPointer)
                    cameraPointer = -1;
            });
            RegisterCallback<WheelEvent>(evt =>
            {
                if (Observation == null)
                    return;
                float nextZoom = Mathf.Clamp(zoom * Mathf.Exp(-evt.delta.y * 0.045f), 0.45f, 4);
                Vector2 anchor = (Vector2)evt.localMousePosition - contentRect.center;
                cameraOffset = anchor - (anchor - cameraOffset) * (nextZoom / zoom);
                zoom = nextZoom;
                MarkDirtyRepaint();
                evt.StopPropagation();
            });
        }

        public void Reset(
            BattleSimulation simulation,
            IReadOnlyDictionary<int, FleetHull> roster,
            bool resetCamera = true
        )
        {
            battle = simulation;
            art.SetFleet(roster);
            ClearEffects();
            Observation = null;
            if (resetCamera)
                CentreCamera();
        }

        public void CentreCamera(SimulationVector position = default)
        {
            zoom = 1;
            float scale = BaseScale;
            cameraOffset = float.IsFinite(scale)
                ? -new Vector2(position.X, -position.Y) * scale
                : Vector2.zero;
            MarkDirtyRepaint();
        }

        public void ClearEffects()
        {
            recent.Clear();
            exits.Clear();
        }

        public void ShowContact(BattleContact contact)
        {
            recent.Add((contact, Time.unscaledTime));
        }

        public bool AnimatingEffects => exits.Count > 0 || recent.Count > 0;

        public void ShowExit(SimulationVector position, bool destroyed)
        {
            exits.Add((position, destroyed, Time.unscaledTime));
        }

        private void Draw(MeshGenerationContext context)
        {
            if (battle == null || contentRect.width < 1 || contentRect.height < 1)
                return;

            bool combatEffects = Observation != null;
            Painter2D painter = context.painter2D;
            Vector2 center = contentRect.center + cameraOffset;
            float scale = BaseScale * zoom;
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

            foreach (LandingSite site in LandingSites)
            {
                Vector2 position = Project(site.Position);
                Color defender = DefendingSites ? Blue : Amber;
                Color attacker = DefendingSites ? Amber : Blue;
                Color color =
                    site.Captured ? attacker
                    : site.Contested ? Shot
                    : defender;
                Ring(painter, position, 11, color);
                Ring(painter, position, 6, color);
            }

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
                    if (art.Radar != null)
                        TacticalArt.DrawImage(context, art.Radar, position, 23, Vector2.down);
                    else
                        Ring(painter, position, 4, Radar);
                }
                foreach (RadioSector sector in Observation.Radio)
                {
                    float age = (battle.Tick - sector.SampledTick) * BattleSimulation.StepSeconds;
                    Color radioColor = new Color(
                        0.65f,
                        0.79f,
                        0.92f,
                        Mathf.Lerp(0.65f, 0.15f, age / 3)
                    );
                    painter.strokeColor = radioColor;
                    painter.BeginPath();
                    painter.MoveTo(Project(sector.Origin));
                    for (int step = 0; step <= 12; step++)
                    {
                        float angle = Mathf.Lerp(sector.Left, sector.Right, step / 12f);
                        var edge =
                            sector.Origin
                            + new SimulationVector(Mathf.Cos(angle), Mathf.Sin(angle))
                                * sector.OuterRadius;
                        painter.LineTo(Project(edge));
                    }
                    painter.ClosePath();
                    painter.Stroke();
                }
                foreach (ObservedWarp warp in Observation.Warp)
                {
                    if (!warp.Departed)
                        Ring(painter, Project(warp.Position), 14 + warp.Charge * 10, Radar);
                }
                Color enemyColor =
                    Observation.Observer?.Fleet == SkirmishScenario.Amber ? Blue : Amber;
                foreach (VisibleShip enemy in Observation.Enemies)
                    DrawOpticalContact(enemy, enemyColor);
                Color allyColor =
                    Observation.Observer?.Fleet == SkirmishScenario.Amber ? Amber : Blue;
                foreach (VisibleShip ally in Observation.OpticalAllies)
                    DrawOpticalContact(ally, allyColor);
            }

            foreach (ShipBody ship in Observation?.OwnShips ?? battle.Ships)
            {
                Vector2 position = Project(ship.Motion.Position);
                Color color = ship.Fleet == SkirmishScenario.Blue ? Blue : Amber;
                if (ship.Shield?.Active(battle.Tick) == true)
                    Ring(painter, position, ship.Shield.Radius * scale, Radar);
                if (ship.IsLandingCraft)
                    DrawLandingCraft(painter, position, ship.Motion.Heading, color);
                else if (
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
                float age = time - mark.Time;
                float progress = age / exitDuration;
                Color color = mark.Destroyed ? Destruction : Radar;
                color.a = 1 - progress;
                Vector2 position = Project(mark.Position);
                Ring(painter, position, 8 + progress * 35, color);
                if (mark.Destroyed)
                {
                    var frame = art.DestructionAt(age);
                    if (frame != null)
                        TacticalArt.DrawImage(context, frame, position, 64, Vector2.down);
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

            const float contactDuration = 0.8f;
            recent.RemoveAll(mark => time - mark.Time >= contactDuration);
            foreach (var mark in recent)
            {
                float age = time - mark.Time;
                float progress = age / contactDuration;
                Color flash = mark.Contact.Kind == ContactKind.ShipCollision ? Amber : Shot;
                flash.a = 1 - progress;
                painter.strokeColor = flash;
                painter.BeginPath();
                Vector2 position = Project(mark.Contact.Position);
                painter.Arc(position, 6 + progress * 21, 0, 360);
                painter.Stroke();
                var frame =
                    mark.Contact.Kind == ContactKind.ProjectileImpact ? art.ImpactAt(age) : null;
                if (combatEffects && frame != null)
                    TacticalArt.DrawImage(context, frame, position, 34, Vector2.down);
            }

            void DrawOpticalContact(VisibleShip contact, Color color)
            {
                Vector2 position = Project(contact.Position);
                if (contact.IsLandingCraft)
                    DrawLandingCraft(painter, position, contact.Heading, color);
                else if (contact.Level == VisualLevel.Bearing)
                {
                    if (art.Bearing != null)
                        TacticalArt.DrawImage(context, art.Bearing, position, 18, Vector2.up * -1);
                    else
                        Ring(painter, position, 5, Color.white);
                }
                else if (
                    contact.Level == VisualLevel.Detailed
                    && contact.Id.HasValue
                    && art.DrawHull(
                        context,
                        contact.Id.Value,
                        position,
                        contact.Heading,
                        Mathf.Max(37, contact.Radius * scale * 4.1f)
                    )
                )
                {
                    Ring(painter, position, Mathf.Max(11, contact.Radius * scale * 1.2f), color);
                }
                else
                {
                    Ring(painter, position, Mathf.Max(11, contact.Radius * scale * 1.2f), color);
                    DrawShip(
                        painter,
                        position,
                        SimulationVector.Zero,
                        contact.Heading,
                        contact.Radius * 0.7f,
                        color,
                        scale
                    );
                }
            }
        }

        private static void DrawLandingCraft(
            Painter2D painter,
            Vector2 center,
            float heading,
            Color color
        )
        {
            var forward = new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));
            var wing = new Vector2(-forward.y, forward.x);
            painter.lineWidth = 1.5f;
            painter.strokeColor = color;
            painter.BeginPath();
            painter.MoveTo(center - forward * 3 + wing * 3);
            painter.LineTo(center + forward * 5);
            painter.LineTo(center - forward * 3 - wing * 3);
            painter.Stroke();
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
