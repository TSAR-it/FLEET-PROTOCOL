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
        private DoctrineProgram diagnosticDoctrine = DoctrineProgram.Assault;
        private readonly DropdownField equipment;
        private readonly Label feedback;
        private readonly VisualElement sandboxFit;
        private readonly VisualElement sandboxGraph;
        private readonly VisualElement campaignGraph;
        private Campaign campaign;
        private readonly Label manifest;
        private readonly Label fitTitle;

        public BattlePreparation(
            FlagshipRefit refit,
            Action<DoctrineProgram, WeaponFit> start,
            Action openGraph
        )
        {
            this.refit = refit;
            AddToClassList("battle-setup");

            var graphPanel = new VisualElement();
            graphPanel.AddToClassList("battle-setup-graph");
            Add(graphPanel);
            graphPanel.Add(Heading("Доктрина синего флота"));
            sandboxGraph = new VisualElement();
            sandboxGraph.AddToClassList("battle-setup-editor");
            graphPanel.Add(sandboxGraph);
            campaignGraph = new VisualElement();
            campaignGraph.Add(Description("Вылет использует сохранённую блок-схему флота."));
            campaignGraph.Add(ActionButton("Открыть FPGraph", openGraph));
            graphPanel.Add(campaignGraph);
            var presets = new VisualElement();
            presets.AddToClassList("range-actions");
            sandboxGraph.Add(presets);
            var standoff = DoctrineProgram.Parse(DoctrineProgram.StandoffText);
            var selected = Description("Выбрано «Сближение».");
            presets.Add(
                ActionButton("Сближение", () => SelectPreset(DoctrineProgram.Assault, "Сближение"))
            );
            presets.Add(ActionButton("Дальний бой", () => SelectPreset(standoff, "Дальний бой")));
            sandboxGraph.Add(selected);
            sandboxGraph.Add(
                Description("Чтобы испытать свою блок-схему, откройте «Полигон» с карты.")
            );

            void SelectPreset(DoctrineProgram program, string name)
            {
                diagnosticDoctrine = program;
                selected.text = $"Выбрано «{name}».";
            }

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
                        var doctrine =
                            campaign == null
                                ? diagnosticDoctrine
                                : DoctrineProgram.Parse(campaign.Doctrine);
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
            sandboxGraph.style.display = data == null ? DisplayStyle.Flex : DisplayStyle.None;
            campaignGraph.style.display = data == null ? DisplayStyle.None : DisplayStyle.Flex;
            manifest.style.display = data == null ? DisplayStyle.None : DisplayStyle.Flex;
            if (data == null)
            {
                ShowEquipment();
                return;
            }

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
