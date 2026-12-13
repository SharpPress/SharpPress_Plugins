using System.ComponentModel.DataAnnotations;

namespace BackupKeeper
{
    public class BackupSettings
    {
        [Display(Name = "backupkeeper.settings.hour")]
        public int HourUtc { get; set; } = 3;

        [Display(Name = "backupkeeper.settings.keep")]
        public int KeepCount { get; set; } = 7;

        [Display(Name = "backupkeeper.settings.dumpPath")]
        public string DumpProgram { get; set; } = "mysqldump";
    }
}
