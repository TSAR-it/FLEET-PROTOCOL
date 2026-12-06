using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace FleetProtocol.Simulation
{
    public enum DoctrineOrder
    {
        Advance,
        Engage,
        Hold,
        Withdraw,
        RequestReinforcement,
    }

    public readonly struct DoctrineDecision
    {
        internal DoctrineDecision(
            string nodeId,
            DoctrineOrder order,
            float distance,
            int reserveId = 0
        )
        {
            NodeId = nodeId;
            Order = order;
            Distance = distance;
            ReserveId = reserveId;
        }

        public string NodeId { get; }
        public DoctrineOrder Order { get; }
        public float Distance { get; }
        public int ReserveId { get; }
    }

    public sealed class DoctrineNode
    {
        public string Id { get; set; }
        public string Action { get; set; }
        public string Value { get; set; }
        public string Yes { get; set; }
        public string No { get; set; }

        public bool IsCondition =>
            Action == "contact" || Action == "ammo-at-most" || Action == "hull-below";
        public bool HasValue =>
            Action == "ammo-at-most"
            || Action == "hull-below"
            || Action == "engage"
            || Action == "reinforce";

        public string ToSource()
        {
            string argument = HasValue ? " " + Value : "";
            return IsCondition
                ? $"{Id}: if {Action}{argument} then {Yes} else {No}"
                : $"{Id}: {Action}{argument}";
        }
    }

    public sealed class DoctrineProgram
    {
        public const string AssaultText =
            "entry supply\n"
            + "supply: if ammo-at-most 0 then retreat else integrity\n"
            + "integrity: if hull-below 32 then retreat else lookout\n"
            + "lookout: if contact then attack else advance\n"
            + "attack: engage 17\n"
            + "advance: advance\n"
            + "retreat: withdraw";

        public static string StandoffText => AssaultText.Replace("engage 17", "engage 29");
        public static DoctrineProgram Assault { get; } = Parse(AssaultText);
        private const int MaxNodes = 64;
        private readonly Dictionary<string, Node> nodes;
        private readonly string entry;

        private DoctrineProgram(Dictionary<string, Node> nodes, string entry, string source)
        {
            this.nodes = nodes;
            this.entry = entry;
            Source = source;
        }

        public string Source { get; }

        public string Entry => entry;

        public static string WriteDraft(string entry, IEnumerable<DoctrineNode> nodes) =>
            $"entry {entry}\n" + string.Join("\n", nodes.Select(node => node.ToSource()));

        public DoctrineNode[] Describe() =>
            nodes
                .Select(pair => new DoctrineNode
                {
                    Id = pair.Key,
                    Action = pair.Value.When switch
                    {
                        Condition.Contact => "contact",
                        Condition.AmmoAtMost => "ammo-at-most",
                        Condition.HullBelow => "hull-below",
                        _ when pair.Value.Order == DoctrineOrder.RequestReinforcement =>
                            "reinforce",
                        _ => pair.Value.Order.ToString().ToLowerInvariant(),
                    },
                    Value =
                        pair.Value.Order == DoctrineOrder.RequestReinforcement
                            ? pair.Value.ShipId.ToString(CultureInfo.InvariantCulture)
                            : pair.Value.Value.ToString("0.#######", CultureInfo.InvariantCulture),
                    Yes = pair.Value.Yes,
                    No = pair.Value.No,
                })
                .ToArray();

        public static DoctrineProgram Parse(string text)
        {
            if (string.IsNullOrWhiteSpace(text) || text.Length > 8192)
                throw new FormatException("Доктрина пуста или превышает 8192 символа.");

            using var reader = new StringReader(text);
            var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
            string entry = null;
            int lineNumber = 0;
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                lineNumber++;
                var tokens = line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0 || tokens[0].StartsWith("#", StringComparison.Ordinal))
                    continue;

                try
                {
                    if (tokens[0] == "entry")
                    {
                        if (entry != null || tokens.Length != 2 || !IsId(tokens[1]))
                            throw new FormatException(
                                "Укажите единственную строку entry <номер или имя узла>."
                            );
                        entry = tokens[1];
                        continue;
                    }

                    string label = tokens[0];
                    if (
                        tokens.Length < 2
                        || !label.EndsWith(":", StringComparison.Ordinal)
                        || !IsId(label.Substring(0, label.Length - 1))
                    )
                        throw new FormatException(
                            "Строка узла должна начинаться с ID и двоеточия."
                        );
                    string id = label.Substring(0, label.Length - 1);
                    if (nodes.Count >= MaxNodes)
                        throw new FormatException("Допустимо не более 64 узлов.");
                    if (!nodes.TryAdd(id, ParseNode(tokens)))
                        throw new FormatException($"Узел {id} уже существует.");
                }
                catch (FormatException error)
                {
                    throw new FormatException($"Строка {lineNumber}. {error.Message}");
                }
            }

            if (entry == null || !nodes.ContainsKey(entry))
                throw new FormatException("Входной узел не определён.");

            var visiting = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in nodes.Keys)
                Validate(id);
            return new DoctrineProgram(nodes, entry, text);

            void Validate(string id)
            {
                if (visited.Contains(id))
                    return;
                if (!nodes.TryGetValue(id, out Node node))
                    throw new FormatException($"Узел {id} не найден.");
                if (!visiting.Add(id))
                    throw new FormatException($"Обнаружен цикл в узле {id}.");
                if (node.When != Condition.None)
                {
                    Validate(node.Yes);
                    Validate(node.No);
                }
                visiting.Remove(id);
                visited.Add(id);
            }
        }

        public DoctrineDecision Evaluate(bool hasContact, float hullPercent, int rounds)
        {
            string id = entry;
            for (int step = 0; step < MaxNodes; step++)
            {
                Node node = nodes[id];
                bool pass;
                switch (node.When)
                {
                    case Condition.Contact:
                        pass = hasContact;
                        break;
                    case Condition.AmmoAtMost:
                        pass = rounds <= node.Value;
                        break;
                    case Condition.HullBelow:
                        pass = hullPercent < node.Value;
                        break;
                    default:
                        return new DoctrineDecision(id, node.Order, node.Value, node.ShipId);
                }
                id = pass ? node.Yes : node.No;
            }
            throw new InvalidOperationException(
                "Doctrine execution exceeded its validated budget."
            );
        }

        private static Node ParseNode(string[] tokens)
        {
            if (tokens[1] == "if")
            {
                if (tokens.Length < 7)
                    throw new FormatException("Ожидается if <условие> then <узел> else <узел>.");
                Condition when = tokens[2] switch
                {
                    "contact" => Condition.Contact,
                    "ammo-at-most" => Condition.AmmoAtMost,
                    "hull-below" => Condition.HullBelow,
                    _ => throw new FormatException("Неизвестное условие."),
                };
                int then = when == Condition.Contact ? 3 : 4;
                if (
                    tokens.Length != then + 4
                    || tokens[then] != "then"
                    || tokens[then + 2] != "else"
                    || !IsId(tokens[then + 1])
                    || !IsId(tokens[then + 3])
                )
                    throw new FormatException("После условия нужны переходы then и else.");
                float value =
                    when == Condition.Contact ? 0
                    : when == Condition.HullBelow ? Number(tokens[3], 0, 100)
                    : AmmoCount(tokens[3]);
                return new Node(when, default, value, tokens[then + 1], tokens[then + 3]);
            }

            if (tokens[1] == "reinforce")
            {
                if (
                    tokens.Length != 3
                    || !int.TryParse(
                        tokens[2],
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out int shipId
                    )
                    || shipId <= 0
                )
                    throw new FormatException("Назначьте конкретный корабль резерва.");
                return new Node(
                    Condition.None,
                    DoctrineOrder.RequestReinforcement,
                    0,
                    null,
                    null,
                    shipId
                );
            }

            DoctrineOrder order = tokens[1] switch
            {
                "advance" => DoctrineOrder.Advance,
                "engage" => DoctrineOrder.Engage,
                "hold" => DoctrineOrder.Hold,
                "withdraw" => DoctrineOrder.Withdraw,
                _ => throw new FormatException("Неизвестная команда."),
            };
            if (tokens.Length != (order == DoctrineOrder.Engage ? 3 : 2))
                throw new FormatException(
                    "Только engage принимает аргумент — дистанцию от 8 до 32."
                );
            float distance = order == DoctrineOrder.Engage ? Number(tokens[2], 8, 32) : 0;
            return new Node(Condition.None, order, distance, null, null);
        }

        private static float Number(string raw, float minimum, float maximum)
        {
            if (
                !float.TryParse(
                    raw,
                    NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture,
                    out float value
                )
                || !float.IsFinite(value)
                || value < minimum
                || value > maximum
            )
                throw new FormatException($"Ожидается число от {minimum} до {maximum}.");
            return value;
        }

        private static int AmmoCount(string raw)
        {
            if (
                !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                || value < 0
                || value > 999
            )
                throw new FormatException("Ожидается целое число боеприпасов от 0 до 999.");
            return value;
        }

        private static bool IsId(string id) =>
            id.Length > 0
            && id.Length <= 32
            && id.All(ch =>
                (ch >= 'a' && ch <= 'z')
                || (ch >= 'A' && ch <= 'Z')
                || (ch >= '0' && ch <= '9')
                || ch == '_'
                || ch == '-'
            );

        private enum Condition
        {
            None,
            Contact,
            AmmoAtMost,
            HullBelow,
        }

        private readonly struct Node
        {
            internal Node(
                Condition when,
                DoctrineOrder order,
                float value,
                string yes,
                string no,
                int shipId = 0
            )
            {
                When = when;
                Order = order;
                Value = value;
                Yes = yes;
                No = no;
                ShipId = shipId;
            }

            internal Condition When { get; }
            internal DoctrineOrder Order { get; }
            internal float Value { get; }
            internal string Yes { get; }
            internal string No { get; }
            internal int ShipId { get; }
        }
    }

    public readonly struct DoctrineTrace
    {
        internal DoctrineTrace(int tick, int shipId, DoctrineDecision decision)
        {
            Tick = tick;
            ShipId = shipId;
            Decision = decision;
        }

        public int Tick { get; }
        public int ShipId { get; }
        public DoctrineDecision Decision { get; }
    }
}
