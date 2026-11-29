using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using DrakiaXYZ.QuestTracker.Components;
using DrakiaXYZ.QuestTracker.Helpers;
using DrakiaXYZ.QuestTracker.VersionChecker;
using EFT;
using EFT.Quests;
using EFT.UI;
using HarmonyLib;
using SPTushonka.Reflection.Patching;
using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DrakiaXYZ.QuestTracker
{
    [BepInPlugin("xyz.drakia.questtracker", "DrakiaXYZ-QuestTracker", "1.7.0")]
    [BepInDependency("com.sptushonka.core", "5.0.0")]
    public class QuestTrackerPlugin : BasePlugin
    {
        public static string PluginFolder = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        public static string ConfigFolder = Path.Combine(PluginFolder, "config");
        internal static TasksScreen ActiveTasksScreen;
        internal static QuestsScreen ActiveQuestsScreen;

        public static Color TrackedColor = new Color(0, 72, 87);
        public static Color TrackedConditionColor = new Color(0, 72, 87);
        public static string TrackedStatus = "Tracked!";
        public static string ConditionTracked = "(Tracked!)";
        private AssetBundle _uiBundle;

        private Il2CppSystem.Collections.Generic.List<RaycastResult> _hits;

        public override void Load()
        {
            if (!TarkovVersion.CheckEftVersion(Log, MetadataHelper.GetMetadata(this), Config))
            {
                throw new Exception($"Invalid EFT Version");
            }

            Settings.Init(Config);
            QuestsTracker.SetLogger(Log);
            Directory.CreateDirectory(ConfigFolder);

            LoadBundle();
            ClassInjector.RegisterTypeInIl2Cpp<QuestTrackerComponent>();
            ClassInjector.RegisterTypeInIl2Cpp<QuestTrackerPanelComponent>();
            AddComponent<QuestTrackerInputComponent>().Plugin = this;

            new MainMenuControllerShowScreenPatch().Enable();
            new NewGamePatch().Enable();

            // Player task list
            new TasksScreenShowPatch().Enable();
            new NotesTaskStatusPatch().Enable();
            new TasksScreenStatusComparePatch().Enable();

            // Vendor quest list
            new QuestsScreenShowPatch().Enable();
            new QuestsListItemUpdateViewPatch().Enable();
            new QuestViewUpdateViewPatch().Enable();

            // Condition tracking
            new QuestObjectiveViewShowPatch().Enable();
        }

        internal void OnUpdate()
        {
            if (!Input.GetMouseButtonDown(1))
            {
                return;
            }

            bool tasksScreenActive = ActiveTasksScreen != null && ActiveTasksScreen.isActiveAndEnabled;
            bool questsScreenActive = ActiveQuestsScreen != null && ActiveQuestsScreen.isActiveAndEnabled;
            var eventSystem = EventSystem.current;
            if ((!tasksScreenActive && !questsScreenActive) || eventSystem == null)
            {
                return;
            }

            var eventData = new PointerEventData(eventSystem) { position = Input.mousePosition };
            _hits ??= new Il2CppSystem.Collections.Generic.List<RaycastResult>();
            _hits.Clear();
            foreach (var raycaster in UnityEngine.Object.FindObjectsByType<GraphicRaycaster>(FindObjectsSortMode.InstanceID))
            {
                raycaster.Raycast(eventData, _hits);
            }

            // Character task list
            if (tasksScreenActive)
            {
                QuestObjectiveView questObjective = GetObjectUnderMouse<QuestObjectiveView>();
                if (questObjective != null)
                {
                    var quest = questObjective._quest;
                    var condition = questObjective.Condition;

                    HandleConditionRightClick(quest, condition);
                    UpdateConditionDescription(questObjective, quest, condition);

                    // Find the parent NotesTask and update the status if necessary
                    NotesTask conditionNotesTask = questObjective.GetComponentInParent<NotesTask>();
                    if (conditionNotesTask != null)
                    {
                        UpdateTaskConditions(conditionNotesTask.gameObject);
                        UpdateTaskStatus(conditionNotesTask);
                    }

                    return;
                }

                NotesTask notesTask = GetObjectUnderMouse<NotesTask>();
                if (notesTask != null)
                {
                    var quest = notesTask._quest;
                    HandleQuestRightClick(quest);

                    // Update the task status
                    UpdateTaskStatus(notesTask);

                    // Update any conditions that may be individually tracked
                    UpdateTaskConditions(notesTask.gameObject);

                    return;
                }
            }

            // Trader task list
            if (questsScreenActive)
            {
                QuestsScreen questScreen = null;

                // Handle toggling quests
                QuestListItemView questListItem = GetObjectUnderMouse<QuestListItemView>();
                if (questListItem != null)
                {
                    HandleQuestRightClick(questListItem.Quest);
                    questListItem.UpdateView();

                    questScreen = questListItem.GetComponentInParent<QuestsScreen>();
                }

                // Handle toggling specific objectives
                QuestObjectiveView questObjective = GetObjectUnderMouse<QuestObjectiveView>();
                if (questObjective != null)
                {
                    var quest = questObjective._quest;
                    var condition = questObjective.Condition;
                    HandleConditionRightClick(quest, condition);

                    questScreen = questObjective.GetComponentInParent<QuestsScreen>();
                }

                // Refresh the UI
                if (questScreen != null)
                {
                    // Update the selected quest list entry
                    var questListView = questScreen.GetComponentInChildren<QuestsListView>();
                    if (questListView != null)
                    {
                        var selected = questListView._selectedQuestView;
                        if (selected != null)
                        {
                            selected.UpdateView();
                        }
                    }

                    // Update the objective list
                    var questView = questScreen.GetComponentInChildren<QuestView>();
                    if (questView != null)
                    {
                        questView.UpdateView();
                        UpdateTaskConditions(questView.gameObject);
                    }
                }
            }
        }

        private void HandleQuestRightClick(Quest quest)
        {
            if (quest == null)
            {
                return;
            }

            // If the quest isn't in progress, don't do anything
            EQuestStatus status = quest.QuestStatus;
            if (status != EQuestStatus.Started && status != EQuestStatus.AvailableForFinish && status != EQuestStatus.MarkedAsFailed)
            {
                return;
            }

            // Toggle whether the quest is tracked
            if (!QuestsTracker.IsTracked(quest))
            {
                QuestsTracker.TrackQuest(quest);
            }
            else
            {
                QuestsTracker.UntrackQuest(quest);
            }
            QuestsTracker.Save();
        }

        private void HandleConditionRightClick(Quest quest, Condition condition)
        {
            if (quest == null || condition == null)
            {
                return;
            }

            // If the quest isn't in progress, don't do anything
            EQuestStatus status = quest.QuestStatus;
            if (status != EQuestStatus.Started && status != EQuestStatus.AvailableForFinish && status != EQuestStatus.MarkedAsFailed)
            {
                return;
            }

            // If the quest isn't tracked, track the quest
            if (!QuestsTracker.IsTracked(quest))
            {
                QuestsTracker.TrackQuest(quest);

                // Special handling of the case where the quest wasn't tracked, but we already tracked the condition, we don't want to _untrack_ it
                if (QuestsTracker.IsTracked(quest, condition))
                {
                    return;
                }
            }

            // Toggle whether the condition is tracked
            if (!QuestsTracker.IsTracked(quest, condition))
            {
                QuestsTracker.TrackCondition(quest, condition);
            }
            else
            {
                QuestsTracker.UntrackCondition(quest, condition);
            }

            QuestsTracker.Save();
        }

        private T GetObjectUnderMouse<T>() where T : Il2CppObjectBase
        {
            for (int i = 0; i < _hits.Count; i++)
            {
                // Loop through the hit, and all parents, to look for the object
                var element = _hits[i].gameObject;
                while (element != null)
                {
                    var targetElement = element.GetComponent<T>();
                    if (targetElement != null)
                    {
                        return targetElement;
                    }

                    element = element.transform?.parent?.gameObject;
                }
            }

            return null;
        }

        /**
         * Update the task "Status" column with the correct value
         */
        private void UpdateTaskStatus(NotesTask notesTask)
        {
            var quest = notesTask._quest;
            var statusLabel = notesTask._statusLabel;
            if (quest == null || statusLabel == null)
            {
                return;
            }

            if (QuestsTracker.IsTracked(quest))
            {
                statusLabel.text = TrackedStatus;
                statusLabel.color = TrackedColor;
                return;
            }

            switch (quest.QuestStatus)
            {
                case EQuestStatus.Started:
                    statusLabel.text = "QuestStatusStarted".Localized();
                    statusLabel.color = notesTask.GetColor("active_font");
                    break;
                case EQuestStatus.AvailableForFinish:
                    statusLabel.text = "QuestStatusSuccess".Localized();
                    statusLabel.color = notesTask.GetColor("finished_font");
                    break;
                case EQuestStatus.MarkedAsFailed:
                    statusLabel.text = "QuestStatusFail".Localized();
                    statusLabel.color = notesTask.GetColor("failed_font");
                    break;
            }
        }

        private void UpdateTaskConditions(GameObject parentObject)
        {
            var questObjectives = parentObject.GetComponentsInChildren<QuestObjectiveView>();
            foreach (var questObjective in questObjectives)
            {
                var quest = questObjective._quest;
                var condition = questObjective.Condition;

                UpdateConditionDescription(questObjective, quest, condition);
            }
        }

        private void LoadBundle()
        {
            var bundlePath = Path.Combine(PluginFolder, "questtrackerui.bundle");
            // EFT strips LoadFromFile, but retains the async entry and its
            // GetAssetBundleBlocking getter. Preserve synchronous setup through
            // those actual native methods instead of the unstripped stub.
            var request = AssetBundle.LoadFromFileAsync(bundlePath);
            var bundle = request?.assetBundle;
            if (bundle == null)
            {
                throw new Exception($"Error loading bundle: {bundlePath}");
            }
            _uiBundle = bundle;
            _uiBundle.hideFlags |= HideFlags.DontUnloadUnusedAsset;

            QuestTrackerPanelComponent.QuestTrackerPanelPrefab = LoadAsset<GameObject>(bundle, "Assets/QuestTrackerPanel.prefab");
            QuestTrackerPanelComponent.QuestEntryPrefab = LoadAsset<GameObject>(bundle, "Assets/QuestEntry.prefab");
            QuestTrackerPanelComponent.QuestObjectivesPrefab = LoadAsset<GameObject>(bundle, "Assets/QuestObjectives.prefab");
        }

        private T LoadAsset<T>(AssetBundle bundle, string assetPath) where T : UnityEngine.Object
        {
            T asset = bundle.LoadAsset(assetPath, Il2CppType.Of<T>())?.TryCast<T>();

            if (asset == null)
            {
                throw new Exception($"Error loading asset {assetPath}");
            }
            // Managed static fields are not native Unity asset roots. Raid scene
            // transitions call UnloadUnusedAssets and otherwise destroy these.
            asset.hideFlags |= HideFlags.DontUnloadUnusedAsset;
            return asset;
        }

        public static void UpdateConditionDescription(QuestObjectiveView questObjective, Quest quest, Condition condition)
        {
            if (quest == null || condition == null)
            {
                return;
            }

            string descriptionText = condition.FormattedDescription;
            if (!condition.IsNecessary)
            {
                descriptionText = "(optional)".Localized(null) + " " + descriptionText;
            }

            if (QuestsTracker.IsTracked(quest, condition))
            {
                descriptionText = descriptionText +
                    " <color=#" + ColorUtility.ToHtmlStringRGB(QuestTrackerPlugin.TrackedConditionColor) + ">" + ConditionTracked + "</color>";
            }

            questObjective._description.text = descriptionText;
        }
    }

    internal class QuestTrackerInputComponent : MonoBehaviour
    {
        public QuestTrackerInputComponent(IntPtr pointer) : base(pointer) { }

        internal QuestTrackerPlugin Plugin;

        private void Update()
        {
            Plugin?.OnUpdate();
        }
    }

    /**
     * The first time a menu screen is shown, fetch the player's quests
     * 
     * Note: We do this here for an easier way of fetching QuestControllerClass after it's populated
     */
    class MainMenuControllerShowScreenPatch : ModulePatch
    {
        private static bool _questsLoaded = false;
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(MainMenuShowOperation), nameof(MainMenuShowOperation.ShowScreen));
        }

        [PatchPostfix]
        public static void PatchPostfix(MainMenuShowOperation __instance)
        {
            if (_questsLoaded) return;
            _questsLoaded = true;
#if DEBUG
            Logger.LogDebug("MenuScreenShowPatch Postfix");
#endif

            // Load list of tracked quests
            if (!QuestsTracker.Load(__instance.QuestController))
            {
                Logger.LogError("Error, unable to load tracked quests. Clearing");
            }
        }
    }

    class TasksScreenShowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(TasksScreen), nameof(TasksScreen.Show));

        [PatchPostfix]
        public static void PatchPostfix(TasksScreen __instance)
            => QuestTrackerPlugin.ActiveTasksScreen = __instance;
    }

    class QuestsScreenShowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(QuestsScreen), nameof(QuestsScreen.Show));

        [PatchPostfix]
        public static void PatchPostfix(QuestsScreen __instance)
            => QuestTrackerPlugin.ActiveQuestsScreen = __instance;
    }

    class QuestsListItemUpdateViewPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(QuestListItemView), nameof(QuestListItemView.UpdateView));

        [PatchPostfix]
        public static void PatchPostfix(QuestListItemView __instance)
        {
            var title = __instance._title;
            var quest = __instance.Quest;
            if (title == null || quest == null)
            {
                return;
            }

            string marker = $" <color=#{ColorUtility.ToHtmlStringRGB(QuestTrackerPlugin.TrackedColor)}>{QuestTrackerPlugin.ConditionTracked}</color>";
            string text = title.text ?? string.Empty;
            if (text.EndsWith(marker, StringComparison.Ordinal))
            {
                text = text[..^marker.Length];
            }

            title.text = QuestsTracker.IsTracked(quest) ? text + marker : text;
        }
    }

    class QuestViewUpdateViewPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(QuestView), nameof(QuestView.UpdateView));

        [PatchPostfix]
        public static void PatchPostfix(QuestView __instance)
        {
            var quest = __instance._quest;
            if (quest != null && __instance._status != null && QuestsTracker.IsTracked(quest))
            {
                __instance._status.text = QuestTrackerPlugin.TrackedStatus;
                __instance._status.color = QuestTrackerPlugin.TrackedColor;
            }
        }
    }

    /**
     * Add the text "(Tracked)" to condition description if task is tracked
     */
    class QuestObjectiveViewShowPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            return AccessTools.Method(typeof(QuestObjectiveView), nameof(QuestObjectiveView.Show));
        }

        [PatchPostfix]
        public static void PatchPostfix(QuestObjectiveView __instance, Quest quest, Condition condition)
        {
            QuestTrackerPlugin.UpdateConditionDescription(__instance, quest, condition);
        }
    }

    /**
     * Set the status text of tracked quests
     */
    class NotesTaskStatusPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(NotesTask), nameof(NotesTask.SetBackgroundsColor));

        [PatchPostfix]
        public static void PatchPostfix(NotesTask __instance)
        {
            var quest = __instance._quest;
            if (quest != null && __instance._statusLabel != null && QuestsTracker.IsTracked(quest))
            {
                __instance._statusLabel.text = QuestTrackerPlugin.TrackedStatus;
                __instance._statusLabel.color = QuestTrackerPlugin.TrackedColor;
            }
        }
    }

    /**
     * To have tracked quests at the top of the task list, override the status comparer class Compare method
     */
    class TasksScreenStatusComparePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
        {
            // First try to find the Task List Fixes implementation
            Type compareClassType = Type.GetType("DrakiaXYZ.TaskListFixes.Comparers.QuestStatusComparer, DrakiaXYZ-TaskListFixes");
            Type[] parameters = { typeof(Quest), typeof(Quest) };
            return (compareClassType == null ? null : AccessTools.Method(compareClassType, "Compare", parameters))
                ?? AccessTools.Method(typeof(QuestStatusComparer), nameof(QuestStatusComparer.Compare), parameters);
        }

        [PatchPostfix]
        public static void PatchPostfix(Quest __0, Quest __1, ref int __result)
        {
            if (__0 == null || __1 == null)
            {
                return;
            }

            bool leftTracked = QuestsTracker.IsTracked(__0);
            bool rightTracked = QuestsTracker.IsTracked(__1);
            if (leftTracked && !rightTracked)
            {
                __result = 1;
            }
            else if (!leftTracked && rightTracked)
            {
                __result = -1;
            }
        }
    }

    /**
     * Add the component every time a match starts
     */
    internal class NewGamePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => typeof(GameWorld).GetMethod(nameof(GameWorld.OnGameStarted));

        [PatchPrefix]
        public static void PatchPrefix(GameWorld __instance)
        {
            QuestTrackerComponent.Enable(__instance);
        }
    }
}
