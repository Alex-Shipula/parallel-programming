namespace Lab4.Api.Models;

public class User
{
    public int Id { get; set; }
    public string Username { get; set; } = null!;

    public List<ApiToken> Tokens { get; set; } = new();
}