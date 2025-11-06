namespace Common
{
    public record Message
    {
        public string Content { get; init; } = string.Empty;
        public string? TargetUser { get; init; }
        public bool IsSystem { get; init; } = false;
        public string Sender { get; init; } = string.Empty;
    }
}
