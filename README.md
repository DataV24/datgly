# AttemptMemory

AttemptMemory es un servidor MCP local (stdio) que guarda los intentos de solución de un proyecto: qué se intentó, si falló o funcionó, por qué y con qué versiones de paquetes. Antes de cambiar algo, el agente consulta la memoria; si un fallo anterior sigue aplicando, lo sabe sin repetirlo. Si las versiones cambiaron desde entonces, puede volver a intentarlo.

Tiene dos herramientas:

- `find_attempts(task, error)`: devuelve como máximo 3 líneas, o `0 attempts.` si no hay nada.
- `log_attempt(goal, attempt, outcome, cause, conditions, files, error, confirms, replaces)`: guarda un registro y responde `logged a1b2c3d4`.

Ejemplo de respuesta de `find_attempts`:

```
[3c9e0c2e] FAILED x1 | VALID | Set busy timeout to 5000 ms in the connection string | cause: Migrations open a second connection that ignores the timeout | goal: Fix SQLite database locked during migrations
```

`VALID` significa que las versiones son las mismas que cuando falló: no lo repitas. `CHANGED (Paquete 9.0.4->10.0.1)` significa que algo cambió y se puede reintentar. `UNVERIFIED` significa que el registro no tiene condiciones.

El agente solo nombra los paquetes que afectan el resultado. Las versiones, el commit, el autor y la firma del error los pone el servidor. Los textos tienen límite de largo, los registros con secretos se rechazan y la carpeta del usuario se cambia por `~`.

Cada registro es un archivo JSON propio en `.attempts/records/` dentro del proyecto, y nunca se edita ni se borra.

## Requisitos

- SDK de .NET 10
- git (opcional; sin git, el commit queda vacío y el autor es `unknown`)

## Compilar y probar

```powershell
dotnet build
```

```powershell
dotnet test
```

## Publicar

```powershell
dotnet publish src/AttemptMemory.Server -c Release -o publish
```

Eso deja `publish/AttemptMemory.Server.exe`. El servidor recibe la raíz del proyecto con `--project`; si falta, usa la carpeta actual:

```powershell
publish/AttemptMemory.Server.exe --project C:\ruta\a\tu\proyecto
```

stdout queda reservado para el protocolo MCP; los logs van a stderr.

## Ver los registros y el uso

Estas dos opciones imprimen y terminan, sin levantar MCP. Las dos aceptan `--project`:

```powershell
AttemptMemory.Server.exe --project C:\ruta\a\tu\proyecto --list
```

```powershell
AttemptMemory.Server.exe --project C:\ruta\a\tu\proyecto --stats
```

- `--list` muestra todos los registros, del más reciente al más antiguo, con el formato de `find_attempts` y su estado contra las versiones actuales, y al final el total.
- `--stats` muestra los registros por resultado, las llamadas a `find_attempts` y cuántas devolvieron algo, las llamadas a `log_attempt`, los rechazos y el promedio de caracteres por respuesta.

Cada llamada a una herramienta agrega una línea a `.attempts/usage.jsonl` con la hora (UTC), la herramienta, la consulta (recortada a 120 caracteres, con la carpeta del usuario como `~`), las líneas devueltas, el largo de la respuesta y si hubo un rechazo. Si escribir ese archivo falla, se avisa por stderr y la herramienta sigue.

## Conectar con Claude Code

1. Publica el servidor. El script lo deja en `%LOCALAPPDATA%\AttemptMemory\server` y al final imprime la ruta del .exe:

   ```powershell
   powershell -ExecutionPolicy Bypass -File scripts/publish.ps1
   ```

2. Regístralo solo para ti, con el alcance local (el de por defecto). No uses el alcance `project` ni `.mcp.json`, porque las rutas son de tu equipo. Windows PowerShell 5.1 se come el `--` al llamar programas, así que corre este comando desde Git Bash, cmd o PowerShell 7:

   ```
   claude mcp add --transport stdio attempts -- "C:\Users\<tú>\AppData\Local\AttemptMemory\server\AttemptMemory.Server.exe" --project "C:\ruta\a\tu\proyecto"
   ```

   Revisa que el comando y los argumentos quedaron exactos con `claude mcp get attempts`. Si falta algo, bórralo con `claude mcp remove attempts` y repítelo.

3. Reinicia Claude Code.
4. En Claude Code escribe `/mcp` y revisa que `attempts` aparezca conectado con sus dos herramientas.

### Actualizar el servidor

Mientras Claude Code está abierto, el .exe está en uso y no se puede reemplazar. Para actualizarlo:

1. Cierra Claude Code.
2. Publica otra vez con `scripts/publish.ps1`. Si el .exe sigue en uso, el script se detiene y te lo dice.
3. Vuelve a abrir Claude Code.

No hace falta registrarlo de nuevo: la ruta no cambia.

## Excluir .attempts/ de git

En esta fase los registros son locales. Para que git no los vea sin tocar el `.gitignore` del proyecto, agrégalos a `.git/info/exclude`:

```powershell
Add-Content .git/info/exclude ".attempts/"
```

## Regla para el archivo de instrucciones del proyecto

Agrega esta regla al archivo de instrucciones del agente (por ejemplo `CLAUDE.md` o `AGENTS.md`) del proyecto donde lo uses:

```
Before a non-trivial change, and whenever an error appears, call
find_attempts. If something took 2 or more tries, call log_attempt
when done.
```
