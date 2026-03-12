namespace AzureTest.Models;

public abstract class GameEvent
{
    public string EventType { get; set; } = string.Empty;
    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.UtcNow;
}

public class PlayerJoinedEvent : GameEvent
{
    public string PlayerName { get; set; } = string.Empty;
    public List<string> AllPlayers { get; set; } = [];
}

public class GameStartedEvent : GameEvent
{
    public string QuizTitle { get; set; } = string.Empty;
    public int TotalQuestions { get; set; }
}

public class QuestionSentEvent : GameEvent
{
    public int QuestionIndex { get; set; }
    public string QuestionText { get; set; } = string.Empty;
    public List<string> Answers { get; set; } = [];
}

public class QuestionAnsweredEvent : GameEvent
{
    public string PlayerName { get; set; } = string.Empty;
    public int QuestionIndex { get; set; }
    public int AnswerIndex { get; set; }
}

public class AllAnsweredEvent : GameEvent
{
    public int QuestionIndex { get; set; }
    public int AnsweredCount { get; set; }
}

public class GameEndedEvent : GameEvent
{
    // TODO: Azure Function will pick this up, correct answers, and generate a report
}

public class SseMessage
{
    public string EventType { get; set; } = string.Empty;
    public object Data { get; set; } = null!;
}
