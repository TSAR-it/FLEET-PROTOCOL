using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class TacticalArt
    {
        private const string ResourcePath = "TacticalArt/";
        private static readonly ushort[] QuadIndices = { 0, 1, 2, 2, 3, 0 };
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

            Bearing = Resources.Load<Sprite>(ResourcePath + "contact_visual_1")?.texture;
        }

        public Texture2D Bearing { get; }
        public FleetProtocol.Simulation.FlagshipRefit Refit { get; }

        public string NameOf(int shipId) =>
            hulls.TryGetValue(shipId, out Hull hull) ? hull.Name : shipId.ToString("D2");

        public bool DrawHull(
            MeshGenerationContext context,
            int id,
            Vector2 center,
            float heading,
            float size
        )
        {
            if (!hulls.TryGetValue(id, out Hull hull))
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
