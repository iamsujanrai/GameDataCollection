namespace GameDataCollection.Models
{
    public class Game
    {
        public long Id { get; set; }
        public required string Name { get; set; }

        /// <summary>Inactive games stay on old records but aren't offered when choosing a game.</summary>
        public bool IsActive { get; set; } = true;
    }
}
