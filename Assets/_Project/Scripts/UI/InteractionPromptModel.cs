using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace DeforestTheForest.UI
{
    public enum PromptActionKind
    {
        Normal,
        Blocked,
        Info
    }

    public struct PromptAction : IEquatable<PromptAction>
    {
        public string Key;
        public string Primary;
        public string Secondary;
        public PromptActionKind Kind;

        public bool Equals(PromptAction other)
        {
            return Key == other.Key && Primary == other.Primary && Secondary == other.Secondary && Kind == other.Kind;
        }

        public override bool Equals(object obj) => obj is PromptAction other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Key, Primary, Secondary, Kind);
    }

    /// <summary>
    /// Structured content of the crosshair interaction prompt: one key tile plus label per action, and an
    /// optional hold-progress value (0..1, negative means no progress bar).
    /// </summary>
    public sealed class InteractionPromptModel
    {
        public const int MaxActions = 4;

        private readonly List<PromptAction> _actions = new List<PromptAction>(MaxActions);

        public IReadOnlyList<PromptAction> Actions => _actions;
        public float Progress { get; set; } = -1f;
        public bool IsEmpty => _actions.Count == 0;

        public void Clear()
        {
            _actions.Clear();
            Progress = -1f;
        }

        public void Add(string key, string primary, string secondary = null, PromptActionKind kind = PromptActionKind.Normal)
        {
            if (_actions.Count >= MaxActions || string.IsNullOrWhiteSpace(primary))
            {
                return;
            }

            _actions.Add(new PromptAction
            {
                Key = key ?? string.Empty,
                Primary = primary.Trim(),
                Secondary = string.IsNullOrWhiteSpace(secondary) ? string.Empty : secondary.Trim(),
                Kind = kind
            });
        }

        public void AddRange(InteractionPromptModel other)
        {
            if (other == null)
            {
                return;
            }

            for (int i = 0; i < other._actions.Count && _actions.Count < MaxActions; i++)
            {
                _actions.Add(other._actions[i]);
            }

            if (other.Progress >= 0f && Progress < 0f)
            {
                Progress = other.Progress;
            }
        }

        public bool SameContentAs(InteractionPromptModel other)
        {
            if (other == null || _actions.Count != other._actions.Count)
            {
                return false;
            }

            for (int i = 0; i < _actions.Count; i++)
            {
                if (!_actions[i].Equals(other._actions[i]))
                {
                    return false;
                }
            }

            return Mathf.Approximately(Progress, other.Progress);
        }

        public void CopyFrom(InteractionPromptModel other)
        {
            _actions.Clear();
            _actions.AddRange(other._actions);
            Progress = other.Progress;
        }
    }

    /// <summary>
    /// Turns the plain-string prompts exposed by interactables into <see cref="PromptAction"/>s.
    /// Format: <c>[KEY] Action  ·  Subject  ·  Detail</c>, several actions separated by <c>|</c>.
    /// A single part is shown as the main label; with two or more parts the second is the main label
    /// (the subject, e.g. "Handelsterminal") and the first plus any detail form the small line.
    /// Strings without <c>[KEY]</c> get <c>defaultKey</c>; <c>Click to ...</c> maps to the LMB tile and
    /// <c>WASD ...</c> to a WASD tile.
    /// </summary>
    public static class InteractionPromptParser
    {
        private static readonly Regex KeyPrefix = new Regex(@"^\[(?<key>[^\]]+)\]\s*(?<rest>.*)$", RegexOptions.Compiled);
        private static readonly Regex WasdPrefix = new Regex(@"^(?<key>WASD)\s+(?<rest>.*)$", RegexOptions.Compiled);
        private static readonly Regex ClickPrefix = new Regex(@"^Click to\s+(?<rest>.*)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly string[] PartSeparators = { "·" };

        public static void Parse(string raw, string defaultKey, InteractionPromptModel into)
        {
            if (into == null || string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string[] segments = raw.Split('|');
            for (int i = 0; i < segments.Length; i++)
            {
                string segment = segments[i].Trim();
                if (segment.Length == 0)
                {
                    continue;
                }

                string key = null;
                string rest = segment;
                PromptActionKind kind = PromptActionKind.Normal;

                Match m = KeyPrefix.Match(segment);
                if (m.Success)
                {
                    key = m.Groups["key"].Value.Trim();
                    rest = m.Groups["rest"].Value;
                }
                else if ((m = WasdPrefix.Match(segment)).Success)
                {
                    key = m.Groups["key"].Value;
                    rest = m.Groups["rest"].Value;
                }
                else if ((m = ClickPrefix.Match(segment)).Success)
                {
                    key = "LMB";
                    rest = m.Groups["rest"].Value;
                }
                else if (LooksBlocked(segment))
                {
                    key = "!";
                    kind = PromptActionKind.Blocked;
                }
                else if (!string.IsNullOrEmpty(defaultKey) && !LooksLikeStatus(segment))
                {
                    key = defaultKey;
                }

                if (key == null)
                {
                    kind = PromptActionKind.Info;
                }

                string primary;
                string secondary;
                SplitLabel(rest, out primary, out secondary);
                into.Add(key, primary, secondary, kind);
            }
        }

        private static bool LooksBlocked(string segment)
        {
            return segment.IndexOf("needs a ", StringComparison.OrdinalIgnoreCase) >= 0
                   || segment.StartsWith("Equip ", StringComparison.OrdinalIgnoreCase)
                   || segment.StartsWith("Buy ", StringComparison.OrdinalIgnoreCase);
        }

        private static bool LooksLikeStatus(string segment)
        {
            return segment.EndsWith(" ON", StringComparison.Ordinal) || segment.EndsWith(" OFF", StringComparison.Ordinal);
        }

        private static void SplitLabel(string label, out string primary, out string secondary)
        {
            string[] parts = label.Split(PartSeparators, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                parts[i] = parts[i].Trim();
            }

            if (parts.Length <= 1)
            {
                primary = parts.Length == 1 ? parts[0] : string.Empty;
                secondary = string.Empty;
                return;
            }

            primary = parts[1];
            secondary = parts[0];
            for (int i = 2; i < parts.Length; i++)
            {
                secondary += "  ·  " + parts[i];
            }
        }
    }
}
