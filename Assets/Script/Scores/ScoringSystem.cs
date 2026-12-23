namespace YARG.Scores
{
    /// <summary>
    /// How the points, stars and percentage of a saved score were worked out. Scores of different systems cannot be
    /// compared, so high scores are kept apart.
    /// </summary>
    public enum ScoringSystem
    {
        // DO NOT change these values, they are saved in the score database!

        Yarg  = 0,
        Combo = 1
    }
}
