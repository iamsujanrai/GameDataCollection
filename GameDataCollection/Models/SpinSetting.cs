namespace GameDataCollection.Models
{
    public class SpinSetting
    {
        public int Id { get; set; }
        public int CooldownHours { get; set; } = 24;
        public int MaxSpinsPerPeriod { get; set; } = 5;

        /// <summary>Spinner / freeplay rules shown in the "Rules" popup on the Spin page (plain text, one rule per line).</summary>
        [System.ComponentModel.DataAnnotations.MaxLength(4000)]
        public string? RulesText { get; set; }
    }
}
