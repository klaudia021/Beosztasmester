namespace Beosztasmester.Models.Data;

public interface ISoftDeletable
{
    DateTime? DeletedAtUtc { get; set; }
}
