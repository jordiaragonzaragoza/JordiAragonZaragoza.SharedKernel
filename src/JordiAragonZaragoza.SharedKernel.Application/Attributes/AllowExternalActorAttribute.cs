namespace JordiAragonZaragoza.SharedKernel.Application.Attributes
{
    using System;

    /// <summary>
    /// Marks a command that can be invoked without authentication by an External actor
    /// (for instance the registration of a new user). It is the explicit alternative to leaving a command
    /// without any declaration: [Authorize] always rejects External actors, so a public command can not
    /// carry it.
    /// <para>
    /// Public commands are reachable by anyone: their handlers must not trust the caller (validate the input,
    /// do not rely on the scope headers, which the caller chooses, and make the operation idempotent).
    /// </para>
    /// <para>
    /// It can not be combined with [Authorize] or [SystemInitiated] (checked by the architecture tests).
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class AllowExternalActorAttribute : Attribute
    {
    }
}
