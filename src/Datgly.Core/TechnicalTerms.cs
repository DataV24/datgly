namespace Datgly.Core;

/// <summary>
/// Common words of programming in Spanish and English, so that a search in one language finds a note written in the other.
/// Words that share their first letters in both (error, proyecto/project) are not needed: the keyword prefix covers most.
/// </summary>
public static class TechnicalTerms
{
    // One line per meaning; the first word is the English one that stands for all.
    // A word with two common meanings (clave: key or password) is left out.
    private static readonly string[] Groups =
    [
        "file files archivo archivos fichero ficheros",
        "folder folders directory directories carpeta carpetas directorio directorios",
        "line lines linea lineas",
        "ending endings final finales fines",
        "text texts texto textos",
        "word words palabra palabras",
        "name names nombre nombres",
        "date dates fecha fechas",
        "time times tiempo tiempos",
        "size sizes tamano tamanos",
        "large grande grandes",
        "slow slowly lento lenta lentos lentas",
        "fast faster rapido rapida rapidos rapidas",
        "empty vacio vacia vacios vacias",
        "wrong incorrecto incorrecta",
        "missing falta faltan faltante",
        "pending pendiente pendientes",
        "expired expires expire vencido vencida vencidos vencidas expira expirado expirada",
        "key keys llave llaves",
        "password passwords contrasena contrasenas",
        "user users usuario usuarios",
        "session sessions sesion sesiones",
        "invitation invitations invite invites invitacion invitaciones",
        "vault vaults boveda bovedas",
        "screen screens pantalla pantallas",
        "button buttons boton botones",
        "window windows ventana ventanas",
        "image images imagen imagenes",
        "server servers servidor servidores",
        "network networks redes",
        "database databases datos",
        "table tables tabla tablas",
        "column columns columna columnas",
        "query queries consulta consultas",
        "request requests peticion peticiones solicitud solicitudes",
        "response responses respuesta respuestas",
        "lock locks locked bloqueo bloqueado bloqueada bloquear",
        "unlock unlocks unlocked desbloquear desbloqueo desbloqueado",
        "thread threads hilo hilos",
        "memory memoria",
        "background fondo",
        "startup start starts starting arranque arrancar inicio iniciar",
        "stop stops stopped detener parar",
        "build builds compile compiles compiled compilar compilacion compilo compila",
        "package packages paquete paquetes",
        "dependency dependencies dependencia dependencias",
        "version versions versiones",
        "install installs installed instalar instalado instalada instalacion",
        "test tests testing prueba pruebas probar",
        "fail fails failed failing failure failures fallo fallos fallar falla fallan",
        "warning warnings advertencia advertencias aviso avisos",
        "fix fixes fixed arreglar arreglo corregir",
        "change changes changed changing cambiar cambio cambios cambia",
        "delete deletes deleted remove removes removed borrar eliminar quitar",
        "edit edits edited editar editado",
        "create creates created crear creado creada",
        "read reads reading leer lectura",
        "write writes writing written escribir escritura escrito",
        "save saves saved guardar guardado",
        "load loads loaded loading cargar carga",
        "upload uploads uploaded subir subida",
        "download downloads downloaded descargar descarga",
        "send sends sent enviar envio",
        "show shows shown mostrar muestra",
        "search searches searching buscar busqueda",
        "sort sorts sorted order orders ordered ordering ordenar ordenada ordenadas ordenado ordenados orden",
        "list lists listed listar lista listas",
        "filter filters filtered filtro filtros filtrar",
        "encrypt encrypts encrypted encryption cifrar cifrado recifrar",
        "crypto cryptographic criptografico criptografica criptograficos criptograficas",
        "generate generates generated generar generado",
        "rotate rotates rotated rotation rotar rotacion",
        "update updates updated updating actualizar actualizacion",
        "retry retries retried reintentar reintento reintentos",
        "execute executes executed ejecutar ejecutado ejecuta",
        "connection connections connect conexion conexiones conectar",
        "deploy deploys deployment despliegue desplegar",
        "environment environments entorno entornos",
        "setting settings configuration configuracion ajuste ajustes",
        "library libraries biblioteca bibliotecas libreria librerias",
        "branch branches rama ramas",
        "merge merges merged fusionar fusion",
        "string strings cadena cadenas",
        "event events evento eventos",
        "shared share shares compartir compartido compartida",
        "schedule scheduled schedules programado programada",
        "random aleatorio aleatoria",
    ];

    private static readonly Dictionary<string, string> Canonical = Build();

    private static Dictionary<string, string> Build()
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in Groups)
        {
            var words = group.Split(' ');
            foreach (var word in words)
                result.Add(word, words[0]);
        }
        return result;
    }

    /// <summary>The word that stands for this one (lowercase, no accents), or the word itself.</summary>
    public static string For(string word) => Canonical.GetValueOrDefault(word, word);
}
