namespace ObdCarScan.Service.Operations;

/// <summary>No se puede hacer ahora (409).</summary>
public sealed class OperationRefusedException(string message) : Exception(message);

/// <summary>La confirmación está incompleta (400). No gasta la clave.</summary>
public sealed class OperationInputException(string message) : Exception(message);

/// <param name="Class">Clase de la sección 7.1.</param>
/// <param name="Reason">Por qué no está disponible ahora.</param>
public sealed record OperationAvailability(string Id, string Title, int Class, bool Available, string? Reason);

/// <param name="Module">Dirección en hexadecimal.</param>
public sealed record PrepareRequest(string Operation, string Module);

/// <summary>Una condición previa que el servicio ha comprobado (sección 7.2).</summary>
public sealed record OperationCondition(string Id, string Text, bool Met);

/// <summary>Algo que solo puede confirmar quien está delante del coche.</summary>
public sealed record OperationConfirmation(string Id, string Text);

/// <param name="Original">El texto viene sin traducir de la base de datos (alemán).</param>
public sealed record OperationFault(int Code, string CodeHex, string Text, bool Original, bool Present);

/// <param name="Key">Clave de un solo uso para ejecutar; null si no se cumple alguna condición.</param>
/// <param name="CopyScanId">La lectura guardada antes de escribir.</param>
public sealed record PreparedOperation(
    string? Key, DateTimeOffset? ExpiresAt, string Operation, string Title, int Address, string Module,
    string Effect, IReadOnlyList<OperationCondition> Conditions, IReadOnlyList<OperationConfirmation> Confirmations,
    IReadOnlyList<OperationFault> Faults, long CopyScanId);

/// <param name="Confirmations">Identificadores de las casillas marcadas.</param>
/// <param name="TypedName">El nombre del módulo, escrito por el usuario.</param>
public sealed record ExecuteRequest(string Key, IReadOnlyList<string> Confirmations, string TypedName);

/// <summary>Cómo terminó una escritura (sección 7.4).</summary>
public enum OperationOutcome
{
    /// <summary>La centralita la aceptó y la relectura lo confirma.</summary>
    Verified,
    /// <summary>La centralita dijo que sí, pero al releer hay averías que no se han borrado.</summary>
    Incomplete,
    /// <summary>La centralita dijo que no.</summary>
    Rejected,
    /// <summary>No se sabe si se hizo. No se repite.</summary>
    Unknown,
    /// <summary>No llegó a enviarse nada.</summary>
    Aborted,
}

public enum FaultOutcome
{
    /// <summary>Ya no aparece al releer.</summary>
    Cleared,
    /// <summary>Se borró y ha vuelto: lo que guarda ha empezado de nuevo.</summary>
    Returned,
    /// <summary>Sigue exactamente igual que antes: no se ha borrado.</summary>
    Unchanged,
    /// <summary>Sigue en la lista y no se sabe si ha vuelto o no se borró.</summary>
    Present,
    /// <summary>No estaba antes.</summary>
    New,
    /// <summary>No se ha podido releer.</summary>
    Unread,
}

public sealed record OperationFaultResult(int Code, string CodeHex, string Text, bool Original, FaultOutcome Result);

public sealed record OperationResult(
    OperationOutcome Outcome, string Message, IReadOnlyList<OperationFaultResult> Faults, long CopyScanId,
    long? AfterScanId);

/// <summary>Lo que se publica mientras dura una operación.</summary>
public sealed record OperationProgress(string Operation, int Address, string Step);
