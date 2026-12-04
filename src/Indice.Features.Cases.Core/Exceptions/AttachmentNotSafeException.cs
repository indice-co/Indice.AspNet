namespace Indice.Features.Cases.Core.Exceptions;

/// <summary>The attachment has not been cleared for download.</summary>
public class AttachmentNotSafeException : Exception
{
    /// <summary>Creates an exception for an attachment that is not safe to download.</summary>
    public AttachmentNotSafeException() : base("The attachment is not available for download because it has not been marked safe.") { }

    /// <summary>Creates an exception for an operation that is blocked by attachments that are not marked safe.</summary>
    /// <param name="message">The message that describes what was blocked.</param>
    public AttachmentNotSafeException(string message) : base(message) { }
}
