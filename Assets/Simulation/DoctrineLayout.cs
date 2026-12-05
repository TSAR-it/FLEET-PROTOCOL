using System;

namespace FleetProtocol.Simulation
{
    [Serializable]
    public sealed class DoctrinePosition
    {
        public string id;
        public float x;
        public float y;

        internal DoctrinePosition Copy() =>
            new DoctrinePosition
            {
                id = id,
                x = x,
                y = y,
            };
    }

    [Serializable]
    public sealed class DoctrineProfile
    {
        public string source;
        public DoctrinePosition[] positions;

        internal DoctrineProfile Copy() =>
            new DoctrineProfile
            {
                source = source,
                positions =
                    positions == null
                        ? null
                        : Array.ConvertAll(positions, position => position.Copy()),
            };
    }

    [Serializable]
    public struct DoctrineSwitch
    {
        public int tick;
        public int slot;
    }
}
