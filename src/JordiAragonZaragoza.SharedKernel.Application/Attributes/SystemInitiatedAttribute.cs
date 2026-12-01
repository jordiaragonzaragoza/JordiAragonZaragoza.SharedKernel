namespace JordiAragonZaragoza.SharedKernel.Application.Attributes
{
    using System;

    /// <summary>
    /// Marks a command that the system itself may dispatch as a consequence of something already authorized
    /// (a reactor reacting to a domain event, a handler of an integration event from another bounded context,
    /// a scheduler).
    /// <para>
    /// Alone, the command is SYSTEM ONLY: it is rejected (Forbidden) unless it runs under an execution context whose
    /// executor is a Worker, which only the infrastructure of the workers sets. A request that reaches the API
    /// (executor Service) can never run it.
    /// </para>
    /// <para>
    /// Together with [Authorize], the command can be run by the system OR by a user that satisfies [Authorize]:
    /// the system path is evaluated first (it needs no I/O) and, when it applies, [Authorize] is skipped.
    /// </para>
    /// <para>
    /// Authorization happens once, at the entry point of a flow (the user-initiated command); the rest of the chain
    /// is trusted and audited through the ExecutionContext. Re-authorizing every step would require the original
    /// user to hold permissions for operations they never invoked and would leave flows half applied when a
    /// permission is revoked in the middle.
    /// </para>
    /// <para>
    /// A command must declare [Authorize], [SystemInitiated] or [AllowExternalActor] (checked by the architecture tests).
    /// </para>
    /// </summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
    public sealed class SystemInitiatedAttribute : Attribute
    {
    }
}
