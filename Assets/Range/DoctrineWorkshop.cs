using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class DoctrineWorkshop : VisualElement
    {
        private const string Start = "#start";
        internal static readonly List<string> SlotNames = new List<string>
        {
            "Основная",
            "Резервная I",
            "Резервная II",
        };
        private static readonly string[] Actions =
        {
            "advance",
            "engage",
            "hold",
            "withdraw",
            "contact",
            "ammo-at-most",
            "hull-below",
            "reinforce",
        };
        private static readonly string[] Titles =
        {
            "Сближение",
            "Атака",
            "Удержание позиции",
            "Отход в варп",
            "Есть контакт?",
            "Мало боеприпасов?",
            "Остов повреждён?",
            "Вызвать резерв",
        };
        private readonly Action save;
        private readonly Label feedback;
        private readonly GraphCanvas canvas;
        private readonly ScrollView edits;
        private readonly DropdownField palette;
        private readonly VisualElement workspace;
        private readonly TextField sourceEditor;
        private readonly Button toggleEditor;
        private readonly Dictionary<string, Vector2> positions = new Dictionary<string, Vector2>();
        private Campaign campaign;
        private List<DoctrineNode> nodes = new List<DoctrineNode>();
        private string entry;
        private string selected = Start;
        private string savedSource;
        private IReadOnlyList<DoctrinePosition> savedLayout = Array.Empty<DoctrinePosition>();
        private bool sourceView;
        private string sourceAtSwitch;
        private string visualInSource;
        private int slot;

        public DoctrineWorkshop(Action save)
        {
            this.save = save;
            AddToClassList("fleet-workspace");
            CampaignScreen.LabelIn(this, "FPGraph · Доктрина флота", "range-section-title");
            var toolbar = new VisualElement();
            toolbar.AddToClassList("fleet-toolbar");
            Add(toolbar);
            var slots = new DropdownField(SlotNames, 0);
            slots.AddToClassList("fpgraph-slot");
            slots.RegisterValueChangedCallback(_ =>
            {
                if (campaign == null || slots.index < 0)
                    return;
                slot = slots.index;
                savedSource = campaign.DoctrineAt(slot);
                savedLayout = campaign.PositionsAt(slot);
                Load(savedSource, savedLayout);
            });
            toolbar.Add(slots);
            FleetWorkshop.ActionButton(toolbar, "Сближение", () =>
                Load(DoctrineProgram.AssaultText)
            );
            FleetWorkshop.ActionButton(toolbar, "Дальний бой", () =>
                Load(DoctrineProgram.StandoffText)
            );
            FleetWorkshop.ActionButton(toolbar, "Сохранить доктрину", Save);
            const string addBlock = "Добавить блок…";
            var choices = new List<string> { addBlock };
            choices.AddRange(Titles);
            palette = new DropdownField(choices, 0);
            palette.AddToClassList("fpgraph-slot");
            palette.RegisterValueChangedCallback(_ =>
            {
                int index = palette.index - 1;
                if (index >= 0 && nodes.Count < 64)
                    AddBlock(Actions[index]);
                palette.SetValueWithoutNotify(addBlock);
            });
            toolbar.Add(palette);
            toggleEditor = FleetWorkshop.ActionButton(toolbar, "Текст", SwitchEditor);
            feedback = CampaignScreen.LabelIn(this, "", "fleet-feedback");

            workspace = new VisualElement();
            workspace.AddToClassList("fleet-columns");
            Add(workspace);
            var view = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            view.AddToClassList("fleet-column");
            view.AddToClassList("fpgraph-board");
            workspace.Add(view);
            canvas = new GraphCanvas(Select, Connect, Move, ConnectionStarted);
            view.Add(canvas);
            edits = new ScrollView();
            edits.AddToClassList("fleet-column");
            edits.AddToClassList("fpgraph-inspector");
            workspace.Add(edits);
            sourceEditor = new TextField
            {
                multiline = true,
                verticalScrollerVisibility = ScrollerVisibility.Auto,
                selectAllOnFocus = false,
            };
            sourceEditor.AddToClassList("fpgraph-source");
            sourceEditor.style.display = DisplayStyle.None;
            Add(sourceEditor);
        }

        public void Open(Campaign data)
        {
            var layout = data.PositionsAt(slot);
            if (
                campaign == data
                && savedSource == data.DoctrineAt(slot)
                && savedLayout
                    .Select(position => (position.id, position.x, position.y))
                    .SequenceEqual(layout.Select(position => (position.id, position.x, position.y)))
            )
                return;
            campaign = data;
            savedSource = data.DoctrineAt(slot);
            savedLayout = layout;
            Load(savedSource, savedLayout);
        }

        private void Load(string text, IReadOnlyList<DoctrinePosition> layout = null)
        {
            var program = DoctrineProgram.Parse(text);
            sourceEditor.SetValueWithoutNotify(text);
            nodes = program.Describe().ToList();
            entry = program.Entry;
            visualInSource = DoctrineProgram.WriteDraft(entry, nodes);
            sourceAtSwitch = text;
            selected = Start;
            positions.Clear();
            if (layout != null)
            {
                foreach (var position in layout)
                    if (position.id == Start || nodes.Any(node => node.Id == position.id))
                        positions[position.id] = Clamp(new Vector2(position.x, position.y));
            }

            SetDefaultPosition(Start, new Vector2(220, 18));
            var depths = new Dictionary<string, int>();
            Visit(entry, 1);
            foreach (var node in nodes)
                if (!depths.ContainsKey(node.Id))
                    Visit(node.Id, 1);
            foreach (var level in nodes.GroupBy(node => depths[node.Id]))
            {
                int column = 0;
                foreach (var node in level)
                    SetDefaultPosition(
                        node.Id,
                        new Vector2(22 + column++ * 197, 138 + (level.Key - 1) * 148)
                    );
            }

            void Visit(string id, int depth)
            {
                if (depths.TryGetValue(id, out int previous) && previous >= depth)
                    return;
                depths[id] = depth;
                var node = nodes.First(item => item.Id == id);
                if (node.IsCondition)
                {
                    Visit(node.Yes, depth + 1);
                    Visit(node.No, depth + 1);
                }
            }
            feedback.text = "Перетащите блок за заголовок. Для перехода соедините выход со входом.";
            Rebuild();
        }

        private void SetDefaultPosition(string id, Vector2 point)
        {
            if (!positions.ContainsKey(id))
                positions.Add(id, point);
        }

        private static Vector2 Clamp(Vector2 point) =>
            new Vector2(Mathf.Clamp(point.x, 8, 13000), Mathf.Clamp(point.y, 8, 13000));

        private void Move(string id, Vector2 point)
        {
            positions[id] = Clamp(point);
            canvas.MoveBlock(id, positions[id]);
        }

        private DoctrinePosition[] CurrentLayout() =>
            positions
                .Select(pair => new DoctrinePosition
                {
                    id = pair.Key,
                    x = pair.Value.x,
                    y = pair.Value.y,
                })
                .ToArray();

        private void SwitchEditor()
        {
            if (sourceView && sourceEditor.value != sourceAtSwitch && !ReadSource())
                return;
            if (!sourceView)
            {
                string draft = DoctrineProgram.WriteDraft(entry, nodes);
                if (draft != visualInSource)
                {
                    sourceEditor.SetValueWithoutNotify(draft);
                    visualInSource = draft;
                }
                sourceAtSwitch = sourceEditor.value;
            }
            sourceView = !sourceView;
            toggleEditor.text = sourceView ? "Схема" : "Текст";
            workspace.style.display = sourceView ? DisplayStyle.None : DisplayStyle.Flex;
            sourceEditor.style.display = sourceView ? DisplayStyle.Flex : DisplayStyle.None;
            palette.SetEnabled(!sourceView);
            if (sourceView)
                feedback.text = "";
        }

        private bool ReadSource()
        {
            try
            {
                Load(sourceEditor.value, CurrentLayout());
                return true;
            }
            catch (FormatException error)
            {
                feedback.text = error.Message;
                return false;
            }
        }

        private void Save()
        {
            if (sourceView && !ReadSource())
                return;
            var layout = CurrentLayout();
            string error = sourceView
                ? campaign.SaveGraphSource(slot, sourceEditor.value, layout)
                : campaign.SaveGraph(slot, entry, nodes, layout);
            if (error.Length == 0)
            {
                savedSource = campaign.DoctrineAt(slot);
                savedLayout = campaign.PositionsAt(slot);
                save();
            }
            feedback.text =
                error.Length > 0
                    ? error
                    : "Схема сохранена. Флот использует её в следующем вылете.";
        }

        private void Select(string id)
        {
            selected = id;
            canvas.Highlight(id);
            RenderInspector();
        }

        private void ConnectionStarted(string source, string port)
        {
            feedback.text =
                source == Start
                    ? "Соедините «Старт» с первым блоком."
                    : $"Выход «{(port == "yes" ? "Да" : "Нет")}». Выберите вход следующего блока.";
        }

        private bool Connect(string source, string port, string target)
        {
            if (source == target || target == Start)
            {
                feedback.text = "Выберите вход другого блока.";
                return false;
            }

            if (source == Start)
                entry = target;
            else
            {
                var node = nodes.First(item => item.Id == source);
                if (port == "yes")
                    node.Yes = target;
                else
                    node.No = target;
            }
            feedback.text = "Переход соединён.";
            canvas.SetEntry(entry);
            canvas.MarkDirtyRepaint();
            RenderInspector();
            return true;
        }

        private void Rebuild()
        {
            canvas.UpdateGraph(nodes, positions, entry, selected);
            palette.SetEnabled(nodes.Count < 64);
            RenderInspector();
        }

        private void RenderInspector()
        {
            edits.Clear();
            if (selected == Start)
            {
                var start = FleetWorkshop.Card(edits, "Старт");
                CampaignScreen.LabelIn(
                    start,
                    "Первый блок определяет, с чего флот начнёт проверку доктрины.",
                    "campaign-copy"
                );
                if (entry != null)
                    FleetWorkshop.ActionButton(start, "Разъединить старт", () =>
                    {
                        entry = null;
                        canvas.SetEntry(entry);
                        RenderInspector();
                    });
            }
            else
            {
                var node = nodes.First(item => item.Id == selected);
                var card = FleetWorkshop.Card(edits, TitleOf(node));
                if (node.Action == "reinforce")
                {
                    var reserve = campaign.Fleet.Where(ship => !ship.deployed).ToList();
                    var options = new List<string> { "Выберите корабль" };
                    options.AddRange(
                        reserve.Select(ship =>
                            $"{campaign.Model(ship.variant).name} #{ship.id:0000}"
                        )
                    );
                    int index = reserve.FindIndex(ship =>
                        ship.id.ToString(CultureInfo.InvariantCulture) == node.Value
                    );
                    var ship = new DropdownField(options, index + 1);
                    ship.RegisterValueChangedCallback(_ =>
                    {
                        node.Value =
                            ship.index <= 0
                                ? ""
                                : reserve[ship.index - 1].id.ToString(CultureInfo.InvariantCulture);
                        canvas.UpdateDescription(node);
                    });
                    card.Add(ship);
                }
                else if (node.HasValue)
                {
                    bool attack = node.Action == "engage";
                    bool ammo = node.Action == "ammo-at-most";
                    int minimum = attack ? 8 : 0;
                    int maximum =
                        attack ? 32
                        : ammo ? 999
                        : 100;
                    int.TryParse(node.Value.Split('.')[0], out int current);
                    var value = new SliderInt(
                        attack ? "Дистанция"
                            : ammo ? "Боеприпасы, шт."
                            : "Остов, %",
                        minimum,
                        maximum
                    )
                    {
                        value = Mathf.Clamp(current, minimum, maximum),
                        showInputField = true,
                    };
                    value.RegisterValueChangedCallback(change =>
                    {
                        node.Value = change.newValue.ToString(CultureInfo.InvariantCulture);
                        canvas.UpdateDescription(node);
                    });
                    card.Add(value);
                }
                if (node.IsCondition)
                {
                    if (node.Yes != null)
                        FleetWorkshop.ActionButton(card, "Разъединить «Да»", () =>
                            Disconnect(node, true)
                        );
                    if (node.No != null)
                        FleetWorkshop.ActionButton(card, "Разъединить «Нет»", () =>
                            Disconnect(node, false)
                        );
                }
                FleetWorkshop.ActionButton(card, "Удалить блок", () => Remove(node));
            }
        }

        private void Disconnect(DoctrineNode node, bool yes)
        {
            if (yes)
                node.Yes = null;
            else
                node.No = null;
            canvas.MarkDirtyRepaint();
            RenderInspector();
        }

        private void AddBlock(string action)
        {
            int number = 1;
            while (nodes.Any(node => node.Id == "node" + number))
                number++;
            string id = "node" + number;
            string value =
                action == "engage" ? "17"
                : action == "hull-below" ? "32"
                : "0";
            nodes.Add(
                new DoctrineNode
                {
                    Id = id,
                    Action = action,
                    Value = value,
                }
            );
            Vector2 near = positions[selected] + new Vector2(0, 144);
            while (
                positions.Values.Any(existing =>
                    Mathf.Abs(existing.x - near.x) < 185 && Mathf.Abs(existing.y - near.y) < 110
                )
            )
                near.y += 144;
            positions.Add(id, Clamp(near));
            selected = id;
            Rebuild();
        }

        private void Remove(DoctrineNode node)
        {
            nodes.Remove(node);
            positions.Remove(node.Id);
            if (entry == node.Id)
                entry = null;
            foreach (var other in nodes)
            {
                if (other.Yes == node.Id)
                    other.Yes = null;
                if (other.No == node.Id)
                    other.No = null;
            }
            selected = Start;
            Rebuild();
        }

        private static string TitleOf(DoctrineNode node) =>
            Titles[Array.IndexOf(Actions, node.Action)];

        private static string Describe(DoctrineNode node) =>
            node.Action == "engage" ? $"Дистанция {node.Value}"
            : node.Action == "ammo-at-most" ? $"{node.Value} снарядов или меньше"
            : node.Action == "hull-below" ? $"Остов ниже {node.Value}%"
            : node.Action == "reinforce" ? $"Резерв #{node.Value}"
            : node.IsCondition ? "Проверка сенсоров"
            : "Приказ флоту";

        private sealed class GraphCanvas : VisualElement
        {
            private const float Width = 174;
            private const float Height = 108;
            private static readonly Color YesColor = new Color32(112, 208, 171, 255);
            private static readonly Color NoColor = new Color32(244, 170, 118, 255);
            private static readonly Color StartColor = new Color32(119, 215, 254, 255);

            private readonly Action<string> select;
            private readonly Func<string, string, string, bool> connect;
            private readonly Action<string, Vector2> move;
            private readonly Action<string, string> connecting;
            private readonly Dictionary<string, VisualElement> blocks =
                new Dictionary<string, VisualElement>();
            private readonly Dictionary<string, Label> descriptions =
                new Dictionary<string, Label>();
            private IReadOnlyList<DoctrineNode> nodes;
            private IReadOnlyDictionary<string, Vector2> positions;
            private string entry;
            private string activeSource;
            private string activePort;
            private Vector2 cursor;
            private bool preview;

            public GraphCanvas(
                Action<string> select,
                Func<string, string, string, bool> connect,
                Action<string, Vector2> move,
                Action<string, string> connecting
            )
            {
                this.select = select;
                this.connect = connect;
                this.move = move;
                this.connecting = connecting;
                AddToClassList("fpgraph-canvas");
                generateVisualContent += Draw;
            }

            public void UpdateGraph(
                IReadOnlyList<DoctrineNode> data,
                IReadOnlyDictionary<string, Vector2> layout,
                string first,
                string selection
            )
            {
                nodes = data;
                positions = layout;
                entry = first;
                activeSource = null;
                preview = false;
                blocks.Clear();
                descriptions.Clear();
                Clear();
                AddBlock(Start, "Старт", "Вход в доктрину", false);
                foreach (DoctrineNode node in nodes)
                    AddBlock(node.Id, TitleOf(node), Describe(node), node.IsCondition);
                Highlight(selection);
                Resize();
                MarkDirtyRepaint();
            }

            public void SetEntry(string first)
            {
                entry = first;
                MarkDirtyRepaint();
            }

            public void UpdateDescription(DoctrineNode node) =>
                descriptions[node.Id].text = Describe(node);

            public void Highlight(string id)
            {
                foreach (var pair in blocks)
                    pair.Value.EnableInClassList("fpgraph-selected", pair.Key == id);
            }

            public void MoveBlock(string id, Vector2 position)
            {
                blocks[id].style.left = position.x;
                blocks[id].style.top = position.y;
                Resize();
                MarkDirtyRepaint();
            }

            private void Resize()
            {
                style.width = Mathf.Max(605, positions.Values.Max(point => point.x) + Width + 24);
                style.height = Mathf.Max(360, positions.Values.Max(point => point.y) + Height + 30);
            }

            private void AddBlock(string id, string title, string description, bool condition)
            {
                var block = new VisualElement();
                block.AddToClassList("fpgraph-block");
                block.EnableInClassList("fpgraph-condition", condition);
                block.style.left = positions[id].x;
                block.style.top = positions[id].y;
                Add(block);
                blocks.Add(id, block);
                if (id != Start)
                {
                    var input = new Button(() => Complete(id))
                    {
                        text = "Вход",
                        tooltip = "Присоединить выбранный переход",
                    };
                    input.AddToClassList("fpgraph-input");
                    block.Add(input);
                }

                var handle = CampaignScreen.LabelIn(block, title, "fpgraph-handle");
                descriptions[id] = CampaignScreen.LabelIn(
                    block,
                    description,
                    "fpgraph-description"
                );
                int pointer = -1;
                Vector2 offset = default;
                handle.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0)
                        return;
                    pointer = evt.pointerId;
                    offset = this.WorldToLocal((Vector2)evt.position) - positions[id];
                    handle.CapturePointer(pointer);
                    select(id);
                    evt.StopPropagation();
                });
                handle.RegisterCallback<PointerMoveEvent>(evt =>
                {
                    if (pointer == evt.pointerId && handle.HasPointerCapture(pointer))
                        move(id, this.WorldToLocal((Vector2)evt.position) - offset);
                });
                handle.RegisterCallback<PointerUpEvent>(evt =>
                {
                    if (pointer != evt.pointerId)
                        return;
                    handle.ReleasePointer(pointer);
                    pointer = -1;
                });
                if (id == Start)
                    AddPort(block, id, "start", "Переход", StartColor);
                else if (condition)
                {
                    AddPort(block, id, "yes", "Да", YesColor);
                    AddPort(block, id, "no", "Нет", NoColor);
                }
            }

            private void AddPort(
                VisualElement block,
                string source,
                string port,
                string label,
                Color color
            )
            {
                var output = new VisualElement
                {
                    tooltip = "Перетащить переход или нажать, затем выбрать вход",
                };
                output.AddToClassList("fpgraph-port");
                output.AddToClassList(
                    port == "no" ? "fpgraph-port-right"
                    : port == "yes" ? "fpgraph-port-left"
                    : "fpgraph-port-centre"
                );
                output.style.color = color;
                CampaignScreen.LabelIn(output, label, "fpgraph-port-label");
                block.Add(output);
                int pointer = -1;
                Vector2 origin = default;
                output.RegisterCallback<PointerDownEvent>(evt =>
                {
                    if (evt.button != 0)
                        return;
                    activeSource = source;
                    activePort = port;
                    pointer = evt.pointerId;
                    origin = cursor = this.WorldToLocal((Vector2)evt.position);
                    preview = true;
                    output.CapturePointer(pointer);
                    connecting(source, port);
                    MarkDirtyRepaint();
                    evt.StopPropagation();
                });
                output.RegisterCallback<PointerMoveEvent>(evt =>
                {
                    if (pointer != evt.pointerId || !output.HasPointerCapture(pointer))
                        return;
                    cursor = this.WorldToLocal((Vector2)evt.position);
                    MarkDirtyRepaint();
                });
                output.RegisterCallback<PointerUpEvent>(evt =>
                {
                    if (pointer != evt.pointerId)
                        return;
                    output.ReleasePointer(pointer);
                    pointer = -1;
                    cursor = this.WorldToLocal((Vector2)evt.position);
                    preview = false;
                    if ((cursor - origin).sqrMagnitude > 64)
                    {
                        foreach (var pair in positions)
                        {
                            if (
                                pair.Key != source
                                && pair.Key != Start
                                && new Rect(pair.Value, new Vector2(Width, Height)).Contains(cursor)
                            )
                            {
                                Complete(pair.Key);
                                break;
                            }
                        }
                    }
                    MarkDirtyRepaint();
                });
            }

            private void Complete(string target)
            {
                if (activeSource == null)
                {
                    select(target);
                    return;
                }
                if (connect(activeSource, activePort, target))
                    activeSource = null;
            }

            private Vector2 Outlet(string id, string port) =>
                positions[id]
                + new Vector2(
                    port == "yes" ? 43
                        : port == "no" ? 131
                        : Width / 2,
                    Height - 2
                );

            private void Draw(MeshGenerationContext context)
            {
                if (positions == null)
                    return;
                Link(Start, "start", entry, StartColor);
                foreach (var node in nodes)
                {
                    if (node.IsCondition)
                    {
                        Link(node.Id, "yes", node.Yes, YesColor);
                        Link(node.Id, "no", node.No, NoColor);
                    }
                }
                if (preview && activeSource != null)
                    Curve(Outlet(activeSource, activePort), cursor, StartColor, false);

                void Link(string from, string port, string to, Color color)
                {
                    if (to != null && positions.TryGetValue(to, out var end))
                        Curve(Outlet(from, port), end + new Vector2(Width / 2, 1), color, true);
                }

                void Curve(Vector2 from, Vector2 to, Color color, bool arrow)
                {
                    var painter = context.painter2D;
                    float reach = Mathf.Max(32, Mathf.Abs(to.y - from.y) * 0.4f);
                    painter.lineWidth = 2;
                    painter.strokeColor = color;
                    painter.BeginPath();
                    painter.MoveTo(from);
                    painter.BezierCurveTo(from + Vector2.up * reach, to - Vector2.up * reach, to);
                    painter.Stroke();
                    if (arrow)
                    {
                        painter.BeginPath();
                        painter.MoveTo(to + new Vector2(-5, -6));
                        painter.LineTo(to);
                        painter.LineTo(to + new Vector2(5, -6));
                        painter.Stroke();
                    }
                }
            }
        }
    }
}
