namespace Lab4.Api.Services;

public enum TransferStatus { Ok, InsufficientFunds, NotFound, Deadlock, LockTimeout }

public record TransferResult(TransferStatus Status, string? Message = null, decimal? FromBalance = null);