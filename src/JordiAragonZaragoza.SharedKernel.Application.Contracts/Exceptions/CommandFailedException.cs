namespace JordiAragonZaragoza.SharedKernel.Application.Contracts.Exceptions
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using Ardalis.Result;

    /// <summary>
    /// Thrown when a command dispatched by a reactor (a reaction to an event) finishes with a failed result.
    /// Inside a reactor a failed result can not be returned to anyone: it must surface as an error so the
    /// event is NOT acknowledged silently.
    /// </summary>
    public sealed class CommandFailedException : Exception
    {
        public CommandFailedException()
        {
            this.CommandName = string.Empty;
            this.Status = ResultStatus.Error;
            this.Errors = Array.Empty<string>();
        }

        public CommandFailedException(string message)
            : base(message)
        {
            this.CommandName = string.Empty;
            this.Status = ResultStatus.Error;
            this.Errors = Array.Empty<string>();
        }

        public CommandFailedException(string message, Exception innerException)
            : base(message, innerException)
        {
            this.CommandName = string.Empty;
            this.Status = ResultStatus.Error;
            this.Errors = Array.Empty<string>();
        }

        public CommandFailedException(string commandName, ResultStatus status, IEnumerable<string> errors)
            : base(BuildMessage(commandName, status, errors))
        {
            this.CommandName = commandName;
            this.Status = status;
            this.Errors = (errors ?? []).ToList().AsReadOnly();
        }

        public string CommandName { get; }

        public ResultStatus Status { get; }

        public IReadOnlyCollection<string> Errors { get; }

        /// <summary>
        /// Gets a value indicating whether retrying with the same input can never succeed: invalid input
        /// (validation or business rule) and forbidden or unauthorized access are deterministic.
        /// Any other status (not found, conflict, error...) may be transient, for instance when the data the
        /// reaction needs has not been created or projected yet by another competing consumer.
        /// </summary>
        public bool IsPermanent
            => this.Status is ResultStatus.Invalid or ResultStatus.Forbidden or ResultStatus.Unauthorized;

        private static string BuildMessage(string commandName, ResultStatus status, IEnumerable<string> errors)
            => $"Command {commandName} dispatched by a reactor failed with status {status}: {string.Join("; ", errors ?? [])}";
    }
}
