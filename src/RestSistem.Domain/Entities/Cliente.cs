using RestSistem.Domain.Common;

namespace RestSistem.Domain.Entities;

/// <summary>
/// Todo lo que se edita de un cliente, de una vez (PUT reemplaza la ficha completa). TipoDoc null = sin documento.
/// </summary>
public sealed record FichaCliente(
    TipoCliente Tipo,
    TipoDocumentoCliente? TipoDoc,
    string? NumDoc,
    string Nombres,
    string? Telefono,
    string? Email,
    DateOnly? FechaNacimiento,
    bool AceptaPromociones,
    Guid? UsuarioId);

/// <summary>
/// Cliente o colaborador (CU-39). Agregado propio y GLOBAL: la cartera es la misma en todas las sedes, sin local_id.
/// Datos personales bajo la Ley 29733: promociones solo con consentimiento explícito (RN-99), y en lugar de borrarse se
/// anonimiza (RN-101), porque pedidos, comprobantes y reservas lo referenciarán y el historial debe seguir cuadrando.
/// </summary>
public class Cliente : Entidad
{
    public const int NumDocMaxLength = 15;
    public const int NombresMaxLength = 200;
    public const int TelefonoMaxLength = 20;
    public const int EmailMaxLength = 150;

    /// <summary>RN-101: el nombre que queda al anonimizar.</summary>
    public const string NombreAnonimizado = "Cliente anonimizado";

    /// <summary>Para EF.</summary>
    private Cliente()
    {
    }

    public static Cliente Registrar(FichaCliente ficha, DateTime ahora)
    {
        var cliente = new Cliente();
        cliente.Aplicar(ficha, ahora);
        return cliente;
    }

    public TipoCliente Tipo { get; private set; }

    public TipoDocumentoCliente? TipoDoc { get; private set; }

    public string? NumDoc { get; private set; }

    public string Nombres { get; private set; } = null!;

    public string? Telefono { get; private set; }

    public string? Email { get; private set; }

    /// <summary>RN-99: solo sirve para promociones (cumpleaños), así que solo se guarda con consentimiento.</summary>
    public DateOnly? FechaNacimiento { get; private set; }

    public bool AceptaPromociones { get; private set; }

    /// <summary>RN-99: cuándo aceptó recibir promociones. Null si no las acepta.</summary>
    public DateTime? ConsentimientoEn { get; private set; }

    /// <summary>RN-101: cuándo se suprimieron sus datos. No vuelve atrás.</summary>
    public DateTime? AnonimizadoEn { get; private set; }

    /// <summary>RN-100: solo un Colaborador puede estar vinculado a un usuario del sistema, y a lo sumo a uno.</summary>
    public Guid? UsuarioId { get; private set; }

    public bool EstaAnonimizado => AnonimizadoEn is not null;

    /// <summary>RN-101: un cliente anonimizado ya no tiene datos que editar.</summary>
    public void Actualizar(FichaCliente ficha, DateTime ahora)
    {
        if (EstaAnonimizado)
        {
            throw new ReglaDominioException("El cliente fue anonimizado: sus datos ya no se pueden editar.");
        }

        Aplicar(ficha, ahora);
    }

    /// <summary>RN-99: exige un medio para enviarle las promociones. Conserva la fecha del primer consentimiento.</summary>
    public void OtorgarConsentimiento(DateTime ahora)
    {
        if (Telefono is null && Email is null)
        {
            throw new ReglaDominioException("Para enviarle promociones indica un email o un teléfono.");
        }

        AceptaPromociones = true;
        ConsentimientoEn ??= ahora;
    }

    /// <summary>RN-99: sin consentimiento, la fecha de nacimiento ya no tiene para qué guardarse.</summary>
    public void RetirarConsentimiento()
    {
        AceptaPromociones = false;
        ConsentimientoEn = null;
        FechaNacimiento = null;
    }

    /// <summary>RN-100. Que el usuario exista y no esté vinculado a otro cliente lo verifican el servicio y la BD.</summary>
    public void VincularUsuario(Guid? usuarioId)
    {
        if (usuarioId is not null && Tipo != TipoCliente.Colaborador)
        {
            throw new ReglaDominioException("Solo un colaborador puede vincularse a un usuario del sistema.");
        }

        UsuarioId = usuarioId;
    }

    /// <summary>
    /// RN-101 (supresión, Ley 29733): borra los datos personales y deja la fila, que el historial puede referenciar.
    /// Irreversible. Libera el documento: otro cliente puede registrarse con él.
    /// </summary>
    public void Anonimizar(DateTime ahora)
    {
        if (EstaAnonimizado)
        {
            throw new ReglaDominioException("El cliente ya fue anonimizado.");
        }

        RetirarConsentimiento();
        Nombres = NombreAnonimizado;
        TipoDoc = null;
        NumDoc = null;
        Telefono = null;
        Email = null;
        UsuarioId = null;
        AnonimizadoEn = ahora;
    }

    private void Aplicar(FichaCliente ficha, DateTime ahora)
    {
        var (tipoDoc, numDoc) = Documento(ficha.TipoDoc, ficha.NumDoc);
        var nombres = ficha.Nombres?.Trim();
        if (string.IsNullOrEmpty(nombres))
        {
            throw new ReglaDominioException("Indica el nombre del cliente.");
        }

        if (ficha.FechaNacimiento is not null && !ficha.AceptaPromociones)
        {
            throw new ReglaDominioException("La fecha de nacimiento solo se guarda si el cliente acepta recibir promociones.");
        }

        // Todo se valida antes de asignar: una ficha rechazada no deja la entidad a medio cambiar.
        var telefono = NormalizarTelefono(ficha.Telefono);
        var email = Limpiar(ficha.Email)?.ToLowerInvariant();
        if (ficha.AceptaPromociones && telefono is null && email is null)
        {
            throw new ReglaDominioException("Para enviarle promociones indica un email o un teléfono.");
        }

        if (ficha.UsuarioId is not null && ficha.Tipo != TipoCliente.Colaborador)
        {
            throw new ReglaDominioException("Solo un colaborador puede vincularse a un usuario del sistema.");
        }

        Tipo = ficha.Tipo;
        TipoDoc = tipoDoc;
        NumDoc = numDoc;
        Nombres = nombres;
        Telefono = telefono;
        Email = email;
        UsuarioId = ficha.UsuarioId;

        if (ficha.AceptaPromociones)
        {
            OtorgarConsentimiento(ahora);
            FechaNacimiento = ficha.FechaNacimiento;
        }
        else
        {
            RetirarConsentimiento();
        }
    }

    /// <summary>
    /// RN-143: sin espacios, guiones ni paréntesis, para que "987 654 321" y "987654321" sean el mismo teléfono al
    /// buscar. Null si no queda nada: solo separadores equivale a no darlo.
    /// </summary>
    public static string? NormalizarTelefono(string? telefono)
    {
        var limpio = string.Concat((telefono ?? string.Empty).Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '(' or ')')));
        return limpio.Length == 0 ? null : limpio;
    }

    /// <summary>RN-54: el documento es opcional, pero si se da, va completo y con la forma de su tipo.</summary>
    private static (TipoDocumentoCliente?, string?) Documento(TipoDocumentoCliente? tipo, string? numero)
    {
        var limpio = Limpiar(numero)?.ToUpperInvariant();
        if (tipo is null or TipoDocumentoCliente.Ninguno)
        {
            return limpio is null
                ? (null, null)
                : throw new ReglaDominioException("Indica el tipo de documento del número.");
        }

        if (!FormatoDocumento.Valido(tipo.Value, limpio))
        {
            throw new ReglaDominioException($"El número no es un {tipo} válido.");
        }

        return (tipo, limpio);
    }

    private static string? Limpiar(string? texto) => string.IsNullOrWhiteSpace(texto) ? null : texto.Trim();
}
