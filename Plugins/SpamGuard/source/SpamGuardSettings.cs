using System.ComponentModel.DataAnnotations;

namespace SpamGuard
{
    public class SpamGuardSettings
    {
        [Display(Name = "spamguard.settings.enabled")]
        public bool Enabled { get; set; } = true;

        [Display(Name = "spamguard.settings.paths")]
        public string GuardedPaths { get; set; } = string.Join("\n", SpamRules.DefaultPaths);

        [Display(Name = "spamguard.settings.minSeconds")]
        public int MinSeconds { get; set; } = 3;

        [Display(Name = "spamguard.settings.requireScript")]
        public bool RequireScript { get; set; } = false;

        [Display(Name = "spamguard.settings.maxLinks")]
        public int MaxLinks { get; set; } = 2;

        [Display(Name = "spamguard.settings.maxPerHour")]
        public int MaxPerHour { get; set; } = 20;

        [Display(Name = "spamguard.settings.blockedWords")]
        public string BlockedWords { get; set; } = "";
    }
}
