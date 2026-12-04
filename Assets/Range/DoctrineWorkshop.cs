using System;
using System.Collections.Generic;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class DoctrineWorkshop : VisualElement
    {
        private static readonly List<string> Operations = new List<string>
        {
            "advance",
            "engage",
            "hold",
            "withdraw",
            "contact",
            "ammo-at-most",
            "hull-below",
        };
        private static readonly List<string> Labels = new List<string>
        {
            "Сближение",
            "Атака",
            "Удержание",
            "Отход",
            "Есть контакт",
            "Боезапас ≤",
            "Остов ниже %",
        };

        private readonly Action save;
        private readonly Label feedback;
        private readonly TextField source;
        private readonly GraphCanvas canvas;
        private readonly VisualElement edits;
        private readonly VisualElement graphArea;
        private readonly ScrollView textArea;
        private Campaign campaign;
        private List<DoctrineNode> nodes;
        private string entry;
        private string selected;
        private string savedSource;

        public DoctrineWorkshop(Action save)
        {
            this.save = save;
            AddToClassList("fleet-workspace");
            CampaignScreen.LabelIn(this, "FPGraph · Доктрина флота", "range-section-title");
            var toolbar = new VisualElement();
            toolbar.AddToClassList("fleet-toolbar");
            Add(toolbar);
            FleetWorkshop.ActionButton(toolbar, "Граф", () => ShowGraph(true));
            FleetWorkshop.ActionButton(toolbar, "Текст", () => ShowGraph(false));
            FleetWorkshop.ActionButton(toolbar, "Сближение", () =>
                Load(DoctrineProgram.AssaultText)
            );
            FleetWorkshop.ActionButton(toolbar, "Дальний бой", () =>
                Load(DoctrineProgram.StandoffText)
            );
            FleetWorkshop.ActionButton(toolbar, "Сохранить доктрину", Save);
            feedback = CampaignScreen.LabelIn(this, "", "fleet-feedback");

            graphArea = new VisualElement();
            graphArea.AddToClassList("fleet-columns");
            Add(graphArea);
            var view = new ScrollView();
            view.AddToClassList("fleet-column");
            graphArea.Add(view);
            canvas = new GraphCanvas(id =>
            {
                selected = id;
                Refresh();
            });
            view.Add(canvas);
            edits = new ScrollView();
            edits.AddToClassList("fleet-column");
            graphArea.Add(edits);

            textArea = new ScrollView();
            textArea.AddToClassList("fleet-code-panel");
            Add(textArea);
            source = new TextField { multiline = true, maxLength = 8192 };
            source.AddToClassList("battle-graph-text");
            textArea.Add(source);
            FleetWorkshop.ActionButton(textArea, "Применить текст к графу", () => ApplySource());
            ShowGraph(true);
        }

        public void Open(Campaign data)
        {
            if (campaign != data || savedSource != data.Doctrine)
            {
                campaign = data;
                savedSource = data.Doctrine;
                Load(savedSource);
                ShowGraph(true);
            }
        }

        private void Load(string text)
        {
            if (!Read(text))
                return;
            source.SetValueWithoutNotify(text);
            feedback.text = "";
            Refresh();
        }

        private bool Read(string text)
        {
            try
            {
                var program = DoctrineProgram.Parse(text);
                nodes = program.Describe().ToList();
                entry = program.Entry;
                selected = entry;
                return true;
            }
            catch (FormatException error)
            {
                feedback.text = error.Message;
                return false;
            }
        }

        private void ShowGraph(bool visible)
        {
            if (visible && nodes != null && !Read(source.value))
                return;
            graphArea.style.display = visible ? DisplayStyle.Flex : DisplayStyle.None;
            textArea.style.display = visible ? DisplayStyle.None : DisplayStyle.Flex;
            if (visible && nodes != null)
                Refresh();
        }

        private void ApplySource()
        {
            if (!Read(source.value))
                return;
            feedback.text = "";
            ShowGraph(true);
        }

        private void Save()
        {
            string error = campaign.SaveDoctrine(source.value);
            if (error.Length == 0)
            {
                savedSource = campaign.Doctrine;
                save();
            }
            feedback.text =
                error.Length > 0 ? error : "Доктрина сохранена и будет загружена при вылете.";
        }

        private void UpdateSource()
        {
            source.SetValueWithoutNotify(
                $"entry {entry}\n" + string.Join("\n", nodes.Select(node => node.ToSource()))
            );
        }

        private void Refresh()
        {
            canvas.UpdateGraph(nodes, entry, selected);
            edits.Clear();
            var card = FleetWorkshop.Card(edits, $"Узел · {selected}");
            var options = nodes.Select(node => node.Id).ToList();
            var current = nodes.First(node => node.Id == selected);
            var kind = new DropdownField("Действие", Labels, Operations.IndexOf(current.Action));
            kind.RegisterValueChangedCallback(_ =>
            {
                current.Action = Operations[kind.index];
                current.Value =
                    current.Action == "engage" ? "17"
                    : current.Action == "hull-below" ? "32"
                    : "0";
                if (current.IsCondition)
                {
                    current.Yes ??= nodes
                        .FirstOrDefault(node => node.Id != selected && !node.IsCondition)
                        ?.Id
                        ?? selected;
                    current.No ??= current.Yes;
                }
                UpdateSource();
                Refresh();
            });
            card.Add(kind);
            if (current.HasValue)
            {
                var value = new TextField("Значение") { value = current.Value };
                value.RegisterValueChangedCallback(evt =>
                {
                    current.Value = evt.newValue;
                    UpdateSource();
                });
                card.Add(value);
            }

            if (current.IsCondition)
            {
                AddBranch("Да", current.Yes, next => current.Yes = next);
                AddBranch("Нет", current.No, next => current.No = next);
            }
            FleetWorkshop.ActionButton(
                card,
                selected == entry ? "Входной узел" : "Сделать входным",
                () =>
                {
                    entry = selected;
                    UpdateSource();
                    Refresh();
                },
                selected != entry
            );
            FleetWorkshop.ActionButton(
                card,
                "Удалить узел",
                () =>
                {
                    nodes.Remove(current);
                    selected = entry;
                    UpdateSource();
                    Refresh();
                },
                selected != entry
                    && nodes.All(node =>
                        !node.IsCondition || node.Yes != selected && node.No != selected
                    )
            );

            FleetWorkshop.ActionButton(
                edits,
                "Добавить узел",
                () =>
                {
                    int index = 1;
                    while (nodes.Any(node => node.Id == "node" + index))
                        index++;
                    selected = "node" + index;
                    nodes.Add(
                        new DoctrineNode
                        {
                            Id = selected,
                            Action = "hold",
                            Value = "0",
                        }
                    );
                    UpdateSource();
                    Refresh();
                },
                nodes.Count < 64
            );

            void AddBranch(string title, string target, Action<string> change)
            {
                var branch = new DropdownField(title, options, options.IndexOf(target));
                branch.RegisterValueChangedCallback(evt =>
                {
                    change(evt.newValue);
                    UpdateSource();
                    canvas.MarkDirtyRepaint();
                });
                card.Add(branch);
            }
        }

        private sealed class GraphCanvas : VisualElement
        {
            private IReadOnlyList<DoctrineNode> nodes = Array.Empty<DoctrineNode>();
            private readonly Dictionary<string, VisualElement> blocks =
                new Dictionary<string, VisualElement>();

            public GraphCanvas(Action<string> select)
            {
                AddToClassList("fpgraph-canvas");
                Selected = select;
                generateVisualContent += Draw;
                RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
            }

            private Action<string> Selected { get; }

            public void UpdateGraph(
                IReadOnlyList<DoctrineNode> data,
                string entry,
                string selection
            )
            {
                nodes = data;
                blocks.Clear();
                Clear();
                for (int i = 0; i < nodes.Count; i++)
                {
                    DoctrineNode node = nodes[i];
                    var block = new Button(() => Selected(node.Id))
                    {
                        text =
                            $"{(node.Id == entry ? "Вход · " : "")}{node.Id}\n{Labels[Operations.IndexOf(node.Action)]}",
                    };
                    block.AddToClassList("fpgraph-node");
                    block.EnableInClassList("fpgraph-selected", node.Id == selection);
                    block.style.left = Length.Percent(3 + 32 * (i % 3));
                    block.style.top = 16 + 114 * (i / 3);
                    Add(block);
                    block.RegisterCallback<GeometryChangedEvent>(_ => MarkDirtyRepaint());
                    blocks.Add(node.Id, block);
                }
                style.height = 30 + 114 * ((nodes.Count + 2) / 3);
                MarkDirtyRepaint();
            }

            private void Draw(MeshGenerationContext context)
            {
                foreach (var node in nodes)
                {
                    if (!node.IsCondition)
                        continue;
                    Link(node.Id, node.Yes, new Color32(112, 208, 171, 255));
                    Link(node.Id, node.No, new Color32(244, 170, 118, 255));
                }

                void Link(string from, string to, Color color)
                {
                    if (to == null || !blocks.TryGetValue(to, out var end))
                        return;
                    Rect startBox = blocks[from].layout;
                    Rect endBox = end.layout;
                    if (startBox.width <= 0 || endBox.width <= 0)
                        return;
                    var p = context.painter2D;
                    Vector2 origin = new Vector2(startBox.center.x, startBox.yMax);
                    Vector2 destination = new Vector2(endBox.center.x, endBox.yMin);
                    float bend = origin.y + 16;
                    p.strokeColor = color;
                    p.lineWidth = 1.4f;
                    p.BeginPath();
                    p.MoveTo(origin);
                    p.LineTo(new Vector2(origin.x, bend));
                    p.LineTo(new Vector2(destination.x, bend));
                    p.LineTo(destination);
                    p.Stroke();
                }
            }
        }
    }
}
