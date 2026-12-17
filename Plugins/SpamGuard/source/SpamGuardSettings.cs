using System.ComponentModel.DataAnnotations;

namespace SpamGuard
{
    public class SpamGuardSettings
    {
        [Display(Name = "spamguard.settings.enabled", Description = "spamguard.settings.enabledHelp", GroupName = "spamguard.settings.groups.forms")]
        public bool Enabled { get; set; } = true;

        [Display(Name = "spamguard.settings.paths", Description = "spamguard.settings.pathsHelp", GroupName = "spamguard.settings.groups.forms")]
        [DataType(DataType.MultilineText)]
        public string GuardedPaths { get; set; } = string.Join("\n", SpamRules.DefaultPaths);

        [Display(Name = "spamguard.settings.minSeconds", Description = "spamguard.settings.minSecondsHelp", GroupName = "spamguard.settings.groups.checks")]
        [Range(0, 120)]
        public int MinSeconds { get; set; } = 3;

        [Display(Name = "spamguard.settings.maxLinks", Description = "spamguard.settings.maxLinksHelp", GroupName = "spamguard.settings.groups.checks")]
        [Range(0, 100)]
        public int MaxLinks { get; set; } = 2;

        [Display(Name = "spamguard.settings.maxPerHour", Description = "spamguard.settings.maxPerHourHelp", GroupName = "spamguard.settings.groups.checks")]
        [Range(0, 10000)]
        public int MaxPerHour { get; set; } = 20;

        [Display(Name = "spamguard.settings.requireScript", Description = "spamguard.settings.requireScriptHelp", GroupName = "spamguard.settings.groups.checks")]
        public bool RequireScript { get; set; } = false;

        [Display(Name = "spamguard.settings.blockedWords", Description = "spamguard.settings.blockedWordsHelp", GroupName = "spamguard.settings.groups.words")]
        [DataType(DataType.MultilineText)]
        public string BlockedWords { get; set; } = "";
    }
}
