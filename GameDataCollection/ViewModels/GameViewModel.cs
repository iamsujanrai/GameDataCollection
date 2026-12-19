namespace GameDataCollection.ViewModels
{
    public class GameViewModel
    {
        public long Id { get; set; }
        public string? Name { get; set; }
        public bool IsActive { get; set; } = true;
    }
}
