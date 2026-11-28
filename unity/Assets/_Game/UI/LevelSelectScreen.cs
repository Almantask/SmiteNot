using System;
using System.Collections.Generic;
using System.Text;
using GodGame.Sim;
using UnityEngine;
using UnityEngine.UIElements;

namespace GodGame.UI
{
    /// <summary>Entry shown in the <see cref="LevelSelectScreen"/> campaign or sandbox list.</summary>
    public sealed class LevelMenuEntry
    {
        public LevelMenuEntry(
            string relativeLevelPath,
            LevelData level,
            string sandboxMapId = null,
            string sandboxPlanFile = null,
            string sandboxTitle = null,
            string sandboxSubtitle = null
        )
        {
            RelativeLevelPath = relativeLevelPath;
            Level = level;
            SandboxMapId = sandboxMapId;
            SandboxPlanFile = sandboxPlanFile;
            SandboxTitle = sandboxTitle;
            SandboxSubtitle = sandboxSubtitle;
        }

        public string RelativeLevelPath { get; }
        public LevelData Level { get; }
        public string SandboxMapId { get; }
        public string SandboxPlanFile { get; }
        public string SandboxTitle { get; }
        public string SandboxSubtitle { get; }
        public bool IsSandbox => Level == null;
    }

    /// <summary>
    /// UI Toolkit overlay for selecting Chapter 0 campaign puzzle levels (with saved ★ star progress) or Free Sandbox
    /// battlefields. Pure presentation over <see cref="LevelData"/>.
    /// </summary>
    public sealed class LevelSelectScreen
    {
        public const string StarPrefsPrefix = "smitenot.stars.";

        private readonly VisualElement _backdrop;
        private readonly VisualElement _campaignList;
        private readonly VisualElement _sandboxList;
        private readonly Button _resumeButton;

        public event Action<string> OnSelectCampaignLevel;
        public event Action<string, string> OnSelectSandbox;

        public LevelSelectScreen(VisualElement hostRoot)
        {
            if (hostRoot == null)
            {
                throw new ArgumentNullException(nameof(hostRoot));
            }

            _backdrop = new VisualElement { name = "level-select-backdrop" };
            _backdrop.style.position = Position.Absolute;
            _backdrop.style.left = 0;
            _backdrop.style.top = 0;
            _backdrop.style.right = 0;
            _backdrop.style.bottom = 0;
            _backdrop.style.backgroundColor = new Color(0.03f, 0.05f, 0.08f, 0.84f);
            _backdrop.style.alignItems = Align.Center;
            _backdrop.style.justifyContent = Justify.Center;
            _backdrop.style.display = DisplayStyle.None;

            var card = new VisualElement { name = "level-select-card" };
            card.style.width = new Length(84, LengthUnit.Percent);
            card.style.maxWidth = 960;
            card.style.maxHeight = new Length(88, LengthUnit.Percent);
            card.style.backgroundColor = new Color(0.07f, 0.09f, 0.13f, 0.97f);
            card.style.borderTopWidth = 2;
            card.style.borderBottomWidth = 2;
            card.style.borderLeftWidth = 2;
            card.style.borderRightWidth = 2;
            var goldBorder = new Color(0.84f, 0.68f, 0.36f, 0.80f);
            card.style.borderTopColor = goldBorder;
            card.style.borderBottomColor = goldBorder;
            card.style.borderLeftColor = goldBorder;
            card.style.borderRightColor = goldBorder;
            card.style.borderTopLeftRadius = 10;
            card.style.borderTopRightRadius = 10;
            card.style.borderBottomLeftRadius = 10;
            card.style.borderBottomRightRadius = 10;
            card.style.paddingLeft = 22;
            card.style.paddingRight = 22;
            card.style.paddingTop = 18;
            card.style.paddingBottom = 18;
            card.style.flexDirection = FlexDirection.Column;

            var header = new VisualElement();
            header.style.flexDirection = FlexDirection.Row;
            header.style.justifyContent = Justify.SpaceBetween;
            header.style.alignItems = Align.Center;
            header.style.marginBottom = 12;

            var brandCol = new VisualElement();
            var title = new Label("SMITENOT") { name = "level-select-title" };
            title.style.fontSize = 26;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.color = new Color(0.97f, 0.93f, 0.82f, 1f);

            var subtitle = new Label(
                "Indirect God-Powers Strategy · Shape the world, never touch a soldier (100 m range rule)."
            );
            subtitle.style.fontSize = 13;
            subtitle.style.color = new Color(0.78f, 0.82f, 0.88f, 1f);
            brandCol.Add(title);
            brandCol.Add(subtitle);

            _resumeButton = new Button(Hide)
            {
                text = "Resume Battle [Esc]",
                name = "level-select-resume",
            };
            _resumeButton.style.height = 30;
            _resumeButton.style.paddingLeft = 14;
            _resumeButton.style.paddingRight = 14;
            _resumeButton.style.backgroundColor = new Color(0.16f, 0.22f, 0.30f, 0.95f);
            _resumeButton.style.color = new Color(0.94f, 0.92f, 0.86f, 1f);
            _resumeButton.style.borderTopLeftRadius = 5;
            _resumeButton.style.borderTopRightRadius = 5;
            _resumeButton.style.borderBottomLeftRadius = 5;
            _resumeButton.style.borderBottomRightRadius = 5;

            header.Add(brandCol);
            header.Add(_resumeButton);
            card.Add(header);

            var scroll = new ScrollView(ScrollViewMode.Vertical) { name = "level-select-scroll" };
            scroll.style.flexGrow = 1;

            var campHeader = new Label("CHAPTER 0 — CAMPAIGN PUZZLES");
            campHeader.style.fontSize = 13;
            campHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            campHeader.style.color = new Color(0.92f, 0.76f, 0.38f, 1f);
            campHeader.style.marginBottom = 6;
            scroll.Add(campHeader);

            _campaignList = new VisualElement { name = "level-select-campaign-list" };
            scroll.Add(_campaignList);

            var sandboxHeader = new Label("FREE SANDBOX BATTLEFIELDS (ALL POWERS & TERRAIN)");
            sandboxHeader.style.fontSize = 13;
            sandboxHeader.style.unityFontStyleAndWeight = FontStyle.Bold;
            sandboxHeader.style.color = new Color(0.62f, 0.82f, 0.96f, 1f);
            sandboxHeader.style.marginTop = 14;
            sandboxHeader.style.marginBottom = 6;
            scroll.Add(sandboxHeader);

            _sandboxList = new VisualElement { name = "level-select-sandbox-list" };
            _sandboxList.style.flexDirection = FlexDirection.Row;
            _sandboxList.style.flexWrap = Wrap.Wrap;
            scroll.Add(_sandboxList);

            card.Add(scroll);
            _backdrop.Add(card);
            hostRoot.Add(_backdrop);
        }

        public bool IsVisible => _backdrop.style.display == DisplayStyle.Flex;

        public void Show() => _backdrop.style.display = DisplayStyle.Flex;

        public void Hide() => _backdrop.style.display = DisplayStyle.None;

        public void Toggle()
        {
            if (IsVisible)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        public static int GetSavedStars(string levelId) =>
            string.IsNullOrEmpty(levelId) ? 0 : PlayerPrefs.GetInt(StarPrefsPrefix + levelId, 0);

        public static void SaveBestStars(string levelId, int stars)
        {
            if (string.IsNullOrEmpty(levelId) || stars <= 0)
            {
                return;
            }
            int prev = GetSavedStars(levelId);
            if (stars > prev)
            {
                PlayerPrefs.SetInt(StarPrefsPrefix + levelId, stars);
                PlayerPrefs.Save();
            }
        }

        public void Populate(
            IReadOnlyList<LevelMenuEntry> campaignEntries,
            IReadOnlyList<LevelMenuEntry> sandboxEntries,
            string activeLevelPath
        )
        {
            _campaignList.Clear();
            _sandboxList.Clear();

            if (campaignEntries != null)
            {
                for (int i = 0; i < campaignEntries.Count; i++)
                {
                    var entry = campaignEntries[i];
                    if (entry.Level == null)
                    {
                        continue;
                    }
                    _campaignList.Add(
                        BuildCampaignCard(
                            entry,
                            string.Equals(
                                entry.RelativeLevelPath,
                                activeLevelPath,
                                StringComparison.OrdinalIgnoreCase
                            )
                        )
                    );
                }
            }

            if (sandboxEntries != null)
            {
                for (int i = 0; i < sandboxEntries.Count; i++)
                {
                    _sandboxList.Add(BuildSandboxCard(sandboxEntries[i]));
                }
            }
        }

        private VisualElement BuildCampaignCard(LevelMenuEntry entry, bool isCurrent)
        {
            var lvl = entry.Level;
            var row = new VisualElement { name = "campaign-card-" + lvl.Id };
            row.style.flexDirection = FlexDirection.Row;
            row.style.justifyContent = Justify.SpaceBetween;
            row.style.alignItems = Align.Center;
            row.style.backgroundColor = isCurrent
                ? new Color(0.15f, 0.20f, 0.28f, 0.96f)
                : new Color(0.10f, 0.13f, 0.18f, 0.94f);
            row.style.borderTopWidth = 1;
            row.style.borderBottomWidth = 1;
            row.style.borderLeftWidth = 3;
            row.style.borderRightWidth = 1;
            Color border = isCurrent
                ? new Color(0.95f, 0.78f, 0.36f, 0.95f)
                : new Color(0.32f, 0.38f, 0.48f, 0.75f);
            row.style.borderTopColor = border;
            row.style.borderBottomColor = border;
            row.style.borderLeftColor = new Color(0.88f, 0.72f, 0.34f, 1f);
            row.style.borderRightColor = border;
            row.style.borderTopLeftRadius = 6;
            row.style.borderTopRightRadius = 6;
            row.style.borderBottomLeftRadius = 6;
            row.style.borderBottomRightRadius = 6;
            row.style.paddingLeft = 14;
            row.style.paddingRight = 14;
            row.style.paddingTop = 10;
            row.style.paddingBottom = 10;
            row.style.marginBottom = 8;

            var infoCol = new VisualElement();
            infoCol.style.flexShrink = 1;
            infoCol.style.marginRight = 14;

            var titleRow = new VisualElement();
            titleRow.style.flexDirection = FlexDirection.Row;
            titleRow.style.alignItems = Align.Center;

            var titleLbl = new Label(lvl.Title);
            titleLbl.style.fontSize = 15;
            titleLbl.style.unityFontStyleAndWeight = FontStyle.Bold;
            titleLbl.style.color = new Color(0.97f, 0.94f, 0.86f, 1f);
            titleLbl.style.marginRight = 10;
            titleRow.Add(titleLbl);

            int maxStars = Math.Min(3, 1 + lvl.SideQuests.Count);
            int bestStars = GetSavedStars(lvl.Id);
            var starSb = new StringBuilder();
            for (int s = 0; s < maxStars; s++)
            {
                if (s > 0)
                {
                    starSb.Append(' ');
                }
                starSb.Append(s < bestStars ? "★" : "☆");
            }
            var starLbl = new Label(starSb.ToString());
            starLbl.style.fontSize = 14;
            starLbl.style.color =
                bestStars > 0
                    ? new Color(0.98f, 0.82f, 0.32f, 1f)
                    : new Color(0.55f, 0.60f, 0.68f, 1f);
            titleRow.Add(starLbl);
            infoCol.Add(titleRow);

            if (!string.IsNullOrEmpty(lvl.Briefing))
            {
                var brief = new Label(lvl.Briefing);
                brief.style.fontSize = 12;
                brief.style.color = new Color(0.80f, 0.84f, 0.90f, 1f);
                brief.style.whiteSpace = WhiteSpace.Normal;
                brief.style.marginTop = 3;
                infoCol.Add(brief);
            }

            var toolkitSb = new StringBuilder("Hand: ");
            for (int h = 0; h < lvl.Hand.Count; h++)
            {
                if (h > 0)
                {
                    toolkitSb.Append(", ");
                }
                toolkitSb.Append(lvl.Hand[h].PowerId).Append(" ×").Append(lvl.Hand[h].Charges);
            }
            if (lvl.AllowedPieces.Count > 0)
            {
                toolkitSb.Append("  |  Terrain: ");
                for (int p = 0; p < lvl.AllowedPieces.Count; p++)
                {
                    if (p > 0)
                    {
                        toolkitSb.Append(", ");
                    }
                    toolkitSb.Append(lvl.AllowedPieces[p]);
                }
            }
            var toolkitLbl = new Label(toolkitSb.ToString());
            toolkitLbl.style.fontSize = 11;
            toolkitLbl.style.color = new Color(0.66f, 0.78f, 0.92f, 1f);
            toolkitLbl.style.marginTop = 4;
            infoCol.Add(toolkitLbl);

            string capturedPath = entry.RelativeLevelPath;
            var playBtn = new Button(() =>
            {
                Hide();
                OnSelectCampaignLevel?.Invoke(capturedPath);
            })
            {
                text = isCurrent ? "Restart" : "Play Puzzle",
                name = "play-" + lvl.Id,
            };
            playBtn.style.height = 34;
            playBtn.style.minWidth = 112;
            playBtn.style.unityFontStyleAndWeight = FontStyle.Bold;
            playBtn.style.fontSize = 12;
            playBtn.style.backgroundColor = new Color(0.40f, 0.30f, 0.11f, 0.98f);
            playBtn.style.color = new Color(0.99f, 0.95f, 0.84f, 1f);
            playBtn.style.borderTopWidth = 1;
            playBtn.style.borderBottomWidth = 1;
            playBtn.style.borderLeftWidth = 1;
            playBtn.style.borderRightWidth = 1;
            var playBorder = new Color(0.96f, 0.80f, 0.38f, 1f);
            playBtn.style.borderTopColor = playBorder;
            playBtn.style.borderBottomColor = playBorder;
            playBtn.style.borderLeftColor = playBorder;
            playBtn.style.borderRightColor = playBorder;
            playBtn.style.borderTopLeftRadius = 5;
            playBtn.style.borderTopRightRadius = 5;
            playBtn.style.borderBottomLeftRadius = 5;
            playBtn.style.borderBottomRightRadius = 5;

            row.Add(infoCol);
            row.Add(playBtn);
            return row;
        }

        private VisualElement BuildSandboxCard(LevelMenuEntry entry)
        {
            var box = new VisualElement();
            box.style.width = new Length(48, LengthUnit.Percent);
            box.style.marginRight = 8;
            box.style.marginBottom = 8;
            box.style.paddingLeft = 12;
            box.style.paddingRight = 12;
            box.style.paddingTop = 8;
            box.style.paddingBottom = 8;
            box.style.backgroundColor = new Color(0.10f, 0.13f, 0.18f, 0.94f);
            box.style.borderTopWidth = 1;
            box.style.borderBottomWidth = 1;
            box.style.borderLeftWidth = 1;
            box.style.borderRightWidth = 1;
            var b = new Color(0.34f, 0.48f, 0.64f, 0.7f);
            box.style.borderTopColor = b;
            box.style.borderBottomColor = b;
            box.style.borderLeftColor = b;
            box.style.borderRightColor = b;
            box.style.borderTopLeftRadius = 6;
            box.style.borderTopRightRadius = 6;
            box.style.borderBottomLeftRadius = 6;
            box.style.borderBottomRightRadius = 6;
            box.style.flexDirection = FlexDirection.Row;
            box.style.justifyContent = Justify.SpaceBetween;
            box.style.alignItems = Align.Center;

            var col = new VisualElement();
            col.style.flexShrink = 1;
            var t = new Label(entry.SandboxTitle ?? entry.SandboxMapId);
            t.style.fontSize = 13;
            t.style.unityFontStyleAndWeight = FontStyle.Bold;
            t.style.color = new Color(0.92f, 0.95f, 0.99f, 1f);
            col.Add(t);

            if (!string.IsNullOrEmpty(entry.SandboxSubtitle))
            {
                var sub = new Label(entry.SandboxSubtitle);
                sub.style.fontSize = 11;
                sub.style.color = new Color(0.72f, 0.78f, 0.86f, 1f);
                sub.style.whiteSpace = WhiteSpace.Normal;
                col.Add(sub);
            }

            string mapId = entry.SandboxMapId;
            string planFile = entry.SandboxPlanFile;
            var btn = new Button(() =>
            {
                Hide();
                OnSelectSandbox?.Invoke(mapId, planFile);
            })
            {
                text = "Sandbox",
                name = "sandbox-" + mapId,
            };
            btn.style.height = 28;
            btn.style.paddingLeft = 10;
            btn.style.paddingRight = 10;
            btn.style.fontSize = 11;
            btn.style.unityFontStyleAndWeight = FontStyle.Bold;
            btn.style.backgroundColor = new Color(0.16f, 0.28f, 0.40f, 0.95f);
            btn.style.color = Color.white;
            btn.style.borderTopLeftRadius = 4;
            btn.style.borderTopRightRadius = 4;
            btn.style.borderBottomLeftRadius = 4;
            btn.style.borderBottomRightRadius = 4;

            box.Add(col);
            box.Add(btn);
            return box;
        }
    }
}
