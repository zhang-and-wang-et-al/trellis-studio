using System;
using System.Collections.Generic;

namespace Trellis2.Parameters
{
    public enum ParameterKind { Integer, Number, Switch, Choice, Color }

    /// <summary>How deep the user has "zoomed in". Each level shows everything of the levels before it.</summary>
    public enum DetailLevel { Einfach = 0, Erweitert = 1, Experte = 2 }

    /// <summary>One setting: what it is called, what it does, its limits, and which workflow inputs it drives.</summary>
    public sealed class ParameterDefinition
    {
        public string Key { get; set; } = "";
        public string Group { get; set; } = "";
        public string Label { get; set; } = "";
        public string Help { get; set; } = "";
        public ParameterKind Kind { get; set; }
        public DetailLevel Level { get; set; }
        public object Default { get; set; } = 0;
        public double Min { get; set; }
        public double Max { get; set; }
        public double Step { get; set; } = 1;
        public IReadOnlyList<string> Choices { get; set; } = Array.Empty<string>();
        /// <summary>German display text per choice; missing entries show the raw value.</summary>
        public IReadOnlyDictionary<string, string> ChoiceLabels { get; set; } = new Dictionary<string, string>();
        /// <summary>Workflow inputs as "node.input". Empty = handled in code by the workflow builder.</summary>
        public IReadOnlyList<string> Bindings { get; set; } = Array.Empty<string>();
        /// <summary>Choices are the files the server reports for this "NodeClass.input".</summary>
        public string? ServerChoices { get; set; }
        /// <summary>File names tried in this order when the current value does not exist on the server.</summary>
        public IReadOnlyList<string> Preferred { get; set; } = Array.Empty<string>();
        /// <summary>Only relevant while another parameter has one of these values.</summary>
        public string? VisibleWhenKey { get; set; }
        public IReadOnlyList<string> VisibleWhenValues { get; set; } = Array.Empty<string>();
    }
}
