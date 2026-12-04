using System;
using System.Collections.Generic;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class TacticalArt
    {
        private const string ResourcePath = "TacticalArt/";
        private static readonly ushort[] QuadIndices = { 0, 1, 2, 2, 3, 0 };
        private static readonly int[] DestructionTiming = { 36, 91, 171, 311 };
        private static readonly int[] ImpactTiming = { 24, 48, 80, 120, 172, 240 };
        private readonly Texture2D[] destruction;
        private readonly Texture2D[] impact;
        private readonly Dictionary<int, Hull> fleet = new Dictionary<int, Hull>();
        private readonly Dictionary<int, Hull> hulls = new Dictionary<int, Hull>();

        public TacticalArt()
        {
            var roster = Resources.Load<TextAsset>(ResourcePath + "roster");
            if (roster != null)
            {
                var data = JsonUtility.FromJson<Roster>(roster.text);
                Refit = data.refit;
                foreach (var ship in data.ships)
                {
                    var image = Resources.Load<Sprite>(ResourcePath + ship.modelId);
                    if (image != null)
                        hulls.Add(ship.shipId, new Hull(ship.displayName, image.texture));
                }
            }

            Bearing = Image("battle_contact_unknown");
            Radar = Image("battle_radar");
            destruction = LoadFrames("battle_destruction", DestructionTiming.Length);
            impact = LoadFrames("battle_impact", ImpactTiming.Length);
        }

        public Texture2D Bearing { get; }
        public Texture2D Radar { get; }

        public Texture2D DestructionAt(float age) => FrameAt(destruction, DestructionTiming, age);

        public Texture2D ImpactAt(float age) => FrameAt(impact, ImpactTiming, age);

        private static Texture2D Image(string name) =>
            Resources.Load<Sprite>(ResourcePath + name)?.texture;

        private static Texture2D[] LoadFrames(string name, int count)
        {
            var frames = new Texture2D[count];
            for (int i = 0; i < count; i++)
                frames[i] = Image($"{name}_{i + 1}");
            return frames;
        }

        private static Texture2D FrameAt(Texture2D[] frames, int[] endTimes, float age)
        {
            for (int i = 0; i < frames.Length; i++)
            {
                if (age * 1000 < endTimes[i])
                    return frames[i];
            }
            return null;
        }

        public FleetProtocol.Simulation.FlagshipRefit Refit { get; }

        public void SetFleet(IReadOnlyDictionary<int, FleetHull> roster)
        {
            fleet.Clear();
            if (roster == null)
                return;
            foreach (var pair in roster)
                fleet.Add(
                    pair.Key,
                    new Hull($"{pair.Value.name} #{pair.Key:0000}", Image(pair.Value.model))
                );
        }

        private bool TryHull(int id, out Hull hull) =>
            fleet.TryGetValue(id, out hull) || hulls.TryGetValue(id, out hull);

        public string NameOf(int shipId) =>
            TryHull(shipId, out Hull hull) ? hull.Name : shipId.ToString("D2");

        public bool DrawHull(
            MeshGenerationContext context,
            int id,
            Vector2 center,
            float heading,
            float size
        )
        {
            if (!TryHull(id, out Hull hull) || hull.Texture == null)
                return false;

            var forward = new Vector2(Mathf.Cos(heading), -Mathf.Sin(heading));
            DrawImage(context, hull.Texture, center, size, forward);
            return true;
        }

        public static void DrawImage(
            MeshGenerationContext context,
            Texture2D texture,
            Vector2 center,
            float size,
            Vector2 forward
        )
        {
            Vector2 up = forward * (size * 0.5f);
            var right = new Vector2(-up.y, up.x);
            var mesh = context.Allocate(4, 6, texture);
            mesh.SetNextVertex(VertexAt(center + up - right, 0, 1));
            mesh.SetNextVertex(VertexAt(center + up + right, 1, 1));
            mesh.SetNextVertex(VertexAt(center - up + right, 1, 0));
            mesh.SetNextVertex(VertexAt(center - up - right, 0, 0));
            mesh.SetAllIndices(QuadIndices);
        }

        private static Vertex VertexAt(Vector2 point, float u, float v) =>
            new Vertex
            {
                position = new Vector3(point.x, point.y, Vertex.nearZ),
                uv = new Vector2(u, v),
                tint = Color.white,
            };

        [Serializable]
        private sealed class Roster
        {
            public ShipEntry[] ships = Array.Empty<ShipEntry>();
            public FleetProtocol.Simulation.FlagshipRefit refit = null;
        }

        [Serializable]
        private sealed class ShipEntry
        {
            public int shipId = 0;
            public string modelId = "";
            public string displayName = "";
        }

        private readonly struct Hull
        {
            public Hull(string name, Texture2D texture)
            {
                Name = name;
                Texture = texture;
            }

            public string Name { get; }
            public Texture2D Texture { get; }
        }
    }
}
