using GameDataCollection.Models;

namespace GameDataCollection.ViewModels
{
    public class GameIndexViewModel
    {
        public List<Game> Games { get; set; }

        /// <summary>How many player records use each game (by game id); those can't be deleted.</summary>
        public Dictionary<long, int> RecordCounts { get; set; } = new();
    }
}
