using System;
using System.Collections.Generic;
using System.Linq;
using FleetProtocol.Simulation;
using UnityEngine.UIElements;

namespace FleetProtocol.Range
{
    internal sealed class BattlePreparation : VisualElement
    {
        private readonly FlagshipRefit refit;
        private readonly TextField graph;
        private readonly DropdownField equipment;
        private readonly Label feedback;
        private readonly VisualElement sandboxFit;
        private Campaign campaign;
        private readonly Label manifest;
        private readonly Label fitTitle;

        public BattlePreparation(FlagshipRefit refit, Action<DoctrineProgram, WeaponFit> start)
        {
            this.refit = refit;
            AddToClassList("battle-setup");

            var graphPanel = new VisualElement();
            graphPanel.AddToClassList("battle-setup-graph");
            Add(graphPanel);
            graphPanel.Add(Heading("Доктрина синего флота"));
            var presets = new VisualElement();
            presets.AddToClassList("range-actions");
            graphPanel.Add(presets);
            graph = new TextField { multiline = true, value = DoctrineProgram.AssaultText };
            graph.AddToClassList("battle-graph-text");
            presets.Add(ActionButton("Сближение", () => graph.value = DoctrineProgram.AssaultText));
            presets.Add(
                ActionButton("Дальний бой", () => graph.value = DoctrineProgram.StandoffText)
            );
            graphPanel.Add(graph);
            graphPanel.Add(
                Description(
                    "Узлы выполняются сверху по переходам от entry. Команда engage задаёт дистанцию. hold удерживает исходную позицию, withdraw ведёт к варп-зоне."
                )
            );

            var loadout = new VisualElement();
            loadout.AddToClassList("battle-setup-loadout");
            Add(loadout);
            fitTitle = Heading("Комплектация флагмана");
            loadout.Add(fitTitle);
            sandboxFit = new VisualElement();
            loadout.Add(sandboxFit);
            manifest = Description("");
            loadout.Add(manifest);
            if (refit != null)
            {
                sandboxFit.Add(Description("Обязательный носовой слот " + refit.slotId));
                var choices = new List<string>(refit.AvailableModules());
                equipment = new DropdownField(
                    "Орудие",
                    choices,
                    choices.IndexOf(refit.defaultModuleId)
                );
                sandboxFit.Add(equipment);
            }
            else
                sandboxFit.Add(Description("Стандартное орудие полигона"));

            feedback = Description("");
            feedback.AddToClassList("battle-setup-feedback");
            loadout.Add(feedback);
            loadout.Add(ActionButton("Начать операцию", () =>
                {
                    WeaponFit fit = null;
                    if (
                        campaign == null
                        && this.refit != null
                        && !this.refit.TryFit(equipment.value, out fit, out string error)
                    )
                    {
                        feedback.text = error;
                        return;
                    }

                    try
                    {
                        var doctrine = DoctrineProgram.Parse(graph.value);
                        feedback.text = "";
                        start(doctrine, fit);
                    }
                    catch (FormatException exception)
                    {
                        feedback.text = exception.Message;
                    }
                }));
            if (equipment != null)
                equipment.RegisterValueChangedCallback(_ => ShowEquipment());
            ShowEquipment();
        }

        public void SetCampaign(Campaign data)
        {
            campaign = data;
            fitTitle.text = data == null ? "Комплектация флагмана" : "Состав вылета";
            sandboxFit.style.display = data == null ? DisplayStyle.Flex : DisplayStyle.None;
            manifest.style.display = data == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (data == null)
            {
                ShowEquipment();
                return;
            }

            graph.value = data.Doctrine;
            feedback.text = "";
            manifest.text = string.Join(
                "\n",
                data.Fleet.Where(ship => ship.deployed)
                    .Select(ship =>
                        $"{data.Model(ship.variant).name}{(ship.id == data.Flagship ? " · флагман" : "")} · БК {ship.rounds}"
                    )
            );
        }

        private void ShowEquipment()
        {
            if (refit == null)
                return;
            feedback.text = refit.TryFit(equipment.value, out var fit, out string error)
                ? $"Боеприпас {fit.AmmoId}\nМощность выстрела {fit.ShotPower:F2}"
                : error;
        }

        private static Button ActionButton(string title, Action run)
        {
            var button = new Button(run) { text = title };
            button.AddToClassList("range-restart");
            return button;
        }

        private static Label Heading(string text)
        {
            var label = new Label(text);
            label.AddToClassList("range-section-title");
            return label;
        }

        private static Label Description(string text)
        {
            var label = new Label(text);
            label.AddToClassList("battle-setup-description");
            return label;
        }
    }
}
