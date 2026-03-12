namespace AzureTest.Models;

public class Quiz
{
    public string Title { get; set; } = string.Empty;
    public List<Question> Questions { get; set; } = [];
}

public class Question
{
    public int Index { get; set; }
    public string Text { get; set; } = string.Empty;
    public List<string> Answers { get; set; } = [];
    public int CorrectAnswerIndex { get; set; }
}
