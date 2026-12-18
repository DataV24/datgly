# AttemptMemory

Servidor MCP local (stdio) que guarda los intentos de solución de un proyecto y avisa si un fallo anterior todavía aplica.

## Compilar y probar

- `dotnet build` (las advertencias son errores)
- `dotnet test`

## Reglas

- Antes de una decisión de diseño, lee docs/VISION.md.
- Construye solo la fase en curso; no adelantes fases.
- No agregues herramientas MCP sin que se pida.
- stdout es solo para el protocolo; todo log va a stderr.
- Corre `dotnet test` antes de dar algo por terminado.
- Lines from AttemptMemory about earlier attempts may appear in your context:
  use them. Call mcp__attempts__find_attempts only to search for something
  specific. If something took 2 or more tries, call
  mcp__attempts__log_attempt when done. If they are not in your tool
  list, load them with tool search by name.

<!-- attemptmemory:start -->
For AttemptMemory, write goal, attempt, cause and search text in Spanish.
Never translate error messages.
<!-- attemptmemory:end -->
