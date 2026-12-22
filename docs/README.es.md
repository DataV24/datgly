# Datgly

A version-aware memory of what your coding agents already tried.

> English version: [README.md](../README.md). Guía paso a paso para quien participa en la prueba: [guia-prueba.md](guia-prueba.md).

## Ayuda a probar Datgly

Estoy midiendo qué tan eficaz es Datgly en proyectos reales. Si usas Claude Code en Windows, en Linux x64 o en una Mac con Apple Silicon, puedes ayudar:

1. [Instálalo](#instalarlo-en-un-proyecto) en un proyecto tuyo y úsalo como siempre durante una o dos semanas.
2. Corre `datgly stats --project <carpeta>`. Solo imprime números, nunca el texto de tus búsquedas ni de tus registros.
3. Pega lo que imprime y tus impresiones en [este formulario](https://forms.gle/addfQ8fXesQNxWih7).

Datgly es un servidor MCP local (stdio) que guarda los intentos de solución de un proyecto: qué se intentó, si falló o funcionó, por qué y con qué versiones de paquetes. Antes de cambiar algo, el agente consulta la memoria; si un fallo anterior sigue aplicando, lo sabe sin repetirlo. Si las versiones cambiaron desde entonces, puede volver a intentarlo.

Tiene dos herramientas:

- `find_attempts(task, error)`: devuelve como máximo 3 líneas, o `0 attempts.` si no hay nada.
- `log_attempt(goal, attempt, outcome, cause, conditions, files, error, confirms, replaces)`: guarda un registro y responde `logged a1b2c3d4`.

Ejemplo de respuesta de `find_attempts`:

```
[3c9e0c2e] FAILED 1 report | VALID | OrderBy on a DateTimeOffset column in the query | cause: The SQLite provider cannot translate ORDER BY on DateTimeOffset | goal: List pending invitations by date
```

`VALID` significa que las versiones son las mismas que cuando se registró: las condiciones coinciden, no que el diagnóstico sea correcto. No lo repitas a ciegas; reintenta solo si tienes una razón. `CHANGED (Paquete 9.0.4->10.0.1)` significa que algo cambió y se puede reintentar; no dice que ahora funcione, porque el cambio puede no tener nada que ver con el fallo. `VERSION NOT MEASURED (@sdk)` significa que no se pudo leer la versión a tiempo (un comando lento o, en un hook, un proyecto muy grande), así que no se sabe si cambió. `VALID (no version check)` significa que el registro no tiene condiciones, así que no hay versiones que comparar.

`DOUBTFUL` reemplaza a `WORKED` y `VALID` en una nota cuyo error volvió, después de mostrarla, en dos sesiones o más (después de la v0.4.0). Pide confirmar la causa antes de aplicarla. Se quita al registrar el arreglo correcto con `replaces`, o si la nota ayuda más veces de las que falla.

`other cause: ...` significa que otro registro tiene el mismo intento y resultado pero lo explica de otra forma. `1 report` aparece en una línea FAILED o PARTIAL que tiene un solo registro; `x3` significa que tres registros coinciden. La primera línea propia `WORKED` que siga siendo válida termina en `Try the WORKED fix first; do not reproduce the failure.`, o en `Apply the WORKED fix directly; do not reproduce the failure first.` si la respaldan 2 o más registros o fue confirmada. Si sus versiones cambiaron, la línea pide comprobar que la causa siga siendo cierta. Si el error vuelve después de que el agente ya vio la línea en esa sesión, pide buscar otra causa.

Si un archivo de `files` ya no existe, la línea agrega `file gone: Nombre.cs`; si cambió más de la mitad de sus líneas desde el commit del registro, según git, agrega `file changed: Nombre.cs`. Es solo una nota: no cambia `VALID` ni `CHANGED`. Sin git o sin commit no agrega nada. La búsqueda también suma puntos a un registro cuando el prompt, la tarea o el error nombran uno de sus archivos o clases, sin ruta ni extensión: `MigrationService.cs` y `MigrationService` cuentan igual.

**Qué lee el servidor para medir versiones.** Hoy: los `PackageReference` y los target frameworks (`@framework`) de los `.csproj` y de `Directory.Build.props`, `Directory.Packages.props`, `pubspec.lock` (Dart y Flutter), el SDK de .NET (`@sdk`, de `global.json` o, si no hay, de `dotnet --version` con límite de 3 segundos) y el sistema operativo (`@os`: windows, linux o macos).

Desde v0.2.0, también estos archivos lock, que se detectan solos en cualquier carpeta del proyecto:

- JavaScript: `package-lock.json` (lockfileVersion 1, 2 y 3), `pnpm-lock.yaml` y `yarn.lock` (clásico y Berry).
- Python: `uv.lock`, `poetry.lock`, `Pipfile.lock` y las líneas fijadas con `==` de `requirements*.txt`. Los nombres se comparan como dice PEP 503: `Django_REST.framework` y `django-rest-framework` son el mismo.
- Rust: `Cargo.lock`. Un crate con dos versiones muestra las dos: `1.0.109 | 2.0.52`.
- PHP: `composer.lock` (`packages` y `packages-dev`).
- Versiones del lenguaje: `@node` (`.nvmrc` o `.node-version`; si no, `node --version`), `@python` (`.python-version`; si no, `python --version`), `@rust` (`rust-toolchain.toml` o `rust-toolchain`; si no, `rustc --version`) y `@php` (`php --version`). Como con `@sdk`, el comando solo se corre, con límite de 3 segundos, si algún registro nombra esa clave. En los hooks el límite es de 1 segundo y los comandos corren a la vez.

Solo cuentan las versiones exactas de los archivos lock. Un rango como `^1.2.0` en `package.json` o `>=2` en `pyproject.toml` no es una versión: **sin archivo lock, las versiones de ese ecosistema no se miden**, y `log_attempt` no acepta sus paquetes como condiciones. Se ignoran carpetas como `node_modules`, `.venv`, `venv`, `vendor`, `target`, `bin` y `obj`.

Si el mismo nombre existe en dos ecosistemas (por ejemplo, un paquete en npm y en PyPI), la clave lleva prefijo: `npm:`, `pypi:`, `cargo:`, `composer:`, `nuget:` o `pub:`. `log_attempt` acepta el nombre solo cuando no hay ambigüedad; si la hay, lo rechaza y sugiere las claves con prefijo. Los registros viejos conservan sus claves.

Todavía no: módulos de Go, Maven ni Gradle. En esos proyectos se puede registrar igual, pero sin paquetes que comparar las líneas dicen `VALID (no version check)`.

### Lo que las versiones no ven

- **Docker y otros contenedores.** Datgly lee los archivos del proyecto y corre los comandos del equipo donde está. Si el código corre en un contenedor, `@os`, `@node`, `@python` y similares son los de tu equipo, no los de la imagen. Las versiones de los archivos lock valen en los dos.
- **Monorepos.** Todos los archivos lock que hay bajo `--project` cuentan juntos. Un paquete con dos versiones muestra las dos, así que un cambio en una parte marca `CHANGED` en todo. Para evitarlo, instala Datgly en la carpeta de la parte en que trabajas.
- **Submódulos.** Sus archivos se leen como los de cualquier carpeta, en el commit que tengas. El commit de un registro es el del repositorio principal. Los enlaces a carpetas no se siguen.
- **Todo lo demás.** Una variable de entorno, la configuración de un servidor o un cambio en tu propio código pueden dejar mal un registro `VALID`, y Datgly no puede saberlo.

## ¿Por qué no basta con CLAUDE.md?

Podrías escribir "no ordenes por un DateTimeOffset, SQLite no puede" en `CLAUDE.md` o `AGENTS.md`. Datgly existe porque ese archivo es un mal lugar para eso:

- **Se carga completo en cada sesión, y tiende a crecer.** Cada línea cuesta tokens en cada sesión, tenga o no que ver con la tarea. Un estudio sobre archivos de contexto de repositorio ([Gloaguen et al., 2026](https://arxiv.org/abs/2602.11988)) corrió Claude Code, Codex y Qwen Code en tareas reales con y sin `CLAUDE.md`/`AGENTS.md`: los archivos en general no subieron la tasa de éxito y subieron el costo de inferencia más de 20 % en promedio. Datgly muestra como máximo 3 líneas, y solo las que coinciden.
- **Una línea ahí nunca caduca.** "X no funciona" sigue escrito después de actualizar el paquete que lo hacía fallar. Cada registro de Datgly guarda las versiones en que ocurrió y aparece como `CHANGED` cuando cambian.
- **No aparece en el momento del error.** El archivo se lee al empezar la sesión; el agente tiene que relacionar una línea que leyó hace una hora con el error que tiene delante. El hook de Datgly compara la firma del error en el momento en que falla un comando y pone el registro junto al error.

`log_attempt` rechaza lo que ya se sabe (a la vez el mismo error, el mismo intento, la misma causa, el mismo resultado y las mismas condiciones) con `already known as <id>; no need to log it`.

El agente solo nombra los paquetes que afectan el resultado. Las versiones, el commit, el autor y la firma del error los pone el servidor. Los textos tienen límite de largo, los registros con secretos se rechazan y la carpeta del usuario se cambia por `~`.

Cada registro es un archivo JSON propio en `.attempts/records/` dentro del proyecto, y nunca se edita ni se borra.

## Requisitos

- Windows 10 u 11 de 64 bits, Linux x64, o una Mac con Apple Silicon (M1 o posterior).
- [Claude Code](https://code.claude.com/docs), en la terminal o en la pestaña Code de la app de escritorio de Claude.
- git (opcional; sin git, el commit queda vacío y el autor es `unknown`)

`datgly.exe` (Windows), `datgly-linux-x64` (Linux) y `datgly-osx-arm64` (Mac) son un solo archivo autocontenido: no necesitan .NET instalado.

Las herramientas MCP funcionan con cualquier cliente MCP que levante un servidor stdio local. Los hooks son propios de Claude Code. [Cómo usarlo con Codex CLI, Cursor y otros](other-clients.md) (en inglés).

## Instalarlo en un proyecto

1. Descarga `datgly.exe` del [último Release](https://github.com/DataV24/datgly/releases/latest). El Release trae también su SHA-256 en `datgly.exe.sha256`. Windows marca los archivos descargados: clic derecho en `datgly.exe`, Propiedades, marca Desbloquear y Aceptar.
2. Desde la carpeta donde lo guardaste:

   ```powershell
   .\datgly.exe install --project "C:\ruta\a\tu\proyecto" --language es
   ```

   Para ver antes cada archivo que crearía o cambiaría, agrega `--dry-run`: no cambia nada.

3. Abre una sesión nueva de Claude Code en ese proyecto (si tenías una abierta ahí, ciérrala primero).

`datgly install`:

- se copia a `%USERPROFILE%\.datgly\bin\<versión>\datgly.exe` (`~/.datgly/bin/<versión>/datgly` en Linux y Mac) y registra esa copia, así puedes mover o borrar el .exe que descargaste. Si ya hay otra compilación distinta con la misma versión, usa `bin\<versión>-<hash>\`;
- registra el servidor MCP `datgly` con alcance local (`claude mcp add`, corrido desde la carpeta del proyecto) y `serve --project <tu proyecto>`;
- si no encuentra `claude` en el `PATH`, por ejemplo en alguien que solo usa la app de escritorio, escribe el servidor en `.mcp.json` del proyecto y lo aprueba en `.claude/settings.local.json` con `enabledMcpjsonServers`, así Claude Code no pregunta. Si igual pide aprobar el servidor `datgly` la primera vez, apruébalo; si aparece como pendiente de aprobación, abre `claude` una vez en esa carpeta. Si el `.mcp.json` del proyecto está en git, se detiene sin cambiar nada, porque es un archivo compartido;
- agrega los hooks a `.claude/settings.local.json` sin borrar lo que ya tenga;
- agrega `.attempts/`, `.claude/settings.local.json`, `CLAUDE.local.md` (y `.mcp.json` si lo escribió) a `.git/info/exclude`, sin tocar tu `.gitignore`;
- guarda el idioma de los registros en `.attempts/config.json`: `--language es` (por defecto `en`; si no lo pasas al reinstalar, se conserva). Usa el idioma en que escribes los pedidos. Con `es` también imprime sus mensajes en español;
- escribe la regla de uso, que nombra ese idioma, en `CLAUDE.local.md`, entre `<!-- datgly:start -->` y `<!-- datgly:end -->`. Si el `CLAUDE.md` del proyecto ya tiene la regla escrita a mano, el bloque solo nombra el idioma;
- anota el proyecto en `%USERPROFILE%\.datgly\projects.json`, para que `datgly update` lo actualice;
- al final imprime qué hizo y que hay que abrir una sesión nueva de Claude Code.

Correrlo dos veces no duplica nada. Si `settings.local.json` no es JSON válido, o ya hay otro MCP llamado `datgly`, se detiene sin cambiar nada.

Ten en cuenta:

- Si `settings.local.json` tenía contenido y hay que agregarle los hooks, se reescribe con otro formato (mismo contenido).
- Instalar Datgly es personal, como `settings.local.json`: el `CLAUDE.md` que el proyecto sube a git no cambia.
- Si el proyecto tiene `AGENTS.md` y no tiene `CLAUDE.md`, el `CLAUDE.local.md` nuevo empieza con `@AGENTS.md`, porque Claude Code deja de leer `AGENTS.md` por su cuenta en cuanto existe un `CLAUDE.local.md`.
- Sin git, los registros quedan sin commit y con autor `unknown`.
- Claude Code guarda el alcance local por repositorio. Si instalas en una subcarpeta, `datgly` vale para todo el repo y usa los registros de esa subcarpeta (de la última instalada, si hay varias).

### Quitarlo

```powershell
.\datgly.exe uninstall --project "C:\ruta\a\tu\proyecto"
```

Deshace lo que hizo la instalación y **nunca borra `.attempts/`**: son tus registros. Si no editaste los archivos desde que instalaste, quedan exactamente como estaban; si los editaste, solo quita lo suyo. Para eso, `projects.json` guarda una copia de cómo estaban `settings.local.json`, `CLAUDE.local.md`, `.mcp.json` y el exclude.

### Actualizar

Descarga el `datgly.exe` nuevo y corre:

```powershell
.\datgly.exe update
```

Se copia a `bin\<versión>\`, cambia la ruta del .exe en los hooks y en el servidor MCP de cada proyecto instalado (con `claude mcp add` o en `.mcp.json`, según cómo se instaló) y borra las versiones viejas que ningún proyecto usa, salvo la anterior. Las sesiones abiertas siguen con su versión; una sesión nueva carga la nueva.

### Linux

Descarga `datgly-linux-x64`, dale permiso de ejecución e instálalo igual:

```bash
curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-linux-x64
chmod +x datgly-linux-x64
./datgly-linux-x64 install --project ~/ruta/a/tu/proyecto --language es
```

Para revisar la descarga: `curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-linux-x64.sha256 && sha256sum -c datgly-linux-x64.sha256`. Los demás comandos son iguales con `./datgly-linux-x64` en vez de `.\datgly.exe`, por ejemplo `./datgly-linux-x64 uninstall --project ~/ruta/a/tu/proyecto`. La instalación lo copia a `~/.datgly/bin/<versión>/datgly`, con permiso de ejecución.

### Mac

Para Macs con Apple Silicon. Descárgalo desde la terminal e instálalo igual:

```bash
curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-osx-arm64
chmod +x datgly-osx-arm64
./datgly-osx-arm64 install --project ~/ruta/a/tu/proyecto --language es
```

El archivo no está notarizado por Apple. Si lo descargas con el navegador, macOS puede bloquearlo; `xattr -d com.apple.quarantine datgly-osx-arm64` quita esa marca. Para revisar la descarga: `curl -LO https://github.com/DataV24/datgly/releases/latest/download/datgly-osx-arm64.sha256 && shasum -a 256 -c datgly-osx-arm64.sha256`. Lo demás es como en Linux.

## Comandos

| Comando | Qué hace |
|---|---|
| `datgly install --project <carpeta> [--language <código>] [--dry-run]` | Instala en un proyecto. `--dry-run` solo muestra lo que cambiaría. |
| `datgly uninstall --project <carpeta>` | Deshace la instalación; `.attempts/` se queda. |
| `datgly update` | Apunta todos los proyectos instalados a esta copia de Datgly. |
| `datgly stats --project <carpeta> [--since <fecha>] [--until <fecha>] [--csv]` | Números de uso. Solo números: nunca textos de búsquedas ni de registros. Las fechas, como `2026-12-19` o `2026-12-19T18:30`, son en hora local, y `--until` no se incluye. |
| `datgly list --project <carpeta>` | Todos los registros del proyecto. |
| `datgly publish --project <carpeta> [--remote <nombre>] [--yes]` | Comparte los registros en la rama `attempts`. |
| `datgly fetch --project <carpeta>` | Trae los registros de las fuentes de `.attempts/sources.json`. |
| `datgly serve --project <carpeta>` | El servidor MCP (stdio). Lo abre Claude Code. stdout queda reservado para el protocolo; los logs van a stderr. |
| `datgly hook --project <carpeta>` | Un hook de Claude Code. Lo corre Claude Code y siempre sale con 0. |
| `datgly --version`, `datgly help` | Versión y ayuda. |

Sin argumentos, o con uno desconocido, muestra la ayuda y sale con 1. `list`, `stats`, `publish`, `fetch`, `serve` y `hook` usan la carpeta actual si falta `--project`; `install` y `uninstall` lo piden siempre.

## Ver los registros y el uso

- `datgly list` muestra todos los registros, del más reciente al más antiguo, con el formato de `find_attempts` y su estado contra las versiones actuales, y al final el total.
- `datgly stats` empieza con la versión de Datgly y después muestra los registros por resultado, las llamadas a `find_attempts` y cuántas devolvieron algo, las llamadas a `log_attempt`, los rechazos y el promedio de caracteres por respuesta. Si usas los hooks (ver [Consultas automáticas](#consultas-automáticas)), también muestra los prompts que vio el hook y cuántos tuvieron resultados, las fallas que vio y cuántas tuvieron resultados, y los recordatorios de Stop y cuántos terminaron en un `log_attempt` (uno hecho dentro de los 30 minutos siguientes). De los registros ajenos muestra solo cuántos son y de cuántas fuentes, sin sus nombres.
- `stats` también dice si los avisos sirven. Cada registro que un hook mostró en una sesión cuenta una vez: `did not prevent the failure` si después, en la misma sesión, falló un comando con la firma de error del registro; `no repeat` si no (una sesión todavía abierta cuenta aquí mientras tanto), y `no signal` si el registro no tiene firma. `failed commands without a clear error` son los comandos cuya salida no nombraba ningún error, o solo advertencias; `hook failures seen` no los cuenta. Para comparar, `failures without warning` cuenta las fallas de comandos que no recibieron aviso (cada firma una vez por sesión) y cuántas volvieron a pasar después en la misma sesión de todos modos. Además cuenta los registros que se mostraron más de una vez (`records shown more than once`). Para eso, los hooks guardan en `usage.jsonl` la sesión, el agente (si no es el principal), quién escribió el pedido, la firma de la falla y los ids, firmas y estados de los registros que mostraron.
- `records shown` reparte lo que devolvieron los hooks y `find_attempts` según el estado de cada línea. `hook prompts by origin` separa lo que escribió una persona de los mensajes de compañeros, de otras sesiones y del propio Claude Code; Claude Code no los marca, así que Datgly se guía por cómo empieza el texto. `hook failures of subagents and teammates` cuenta las fallas fuera del agente principal y cuántos agentes las tuvieron.

Cada llamada a una herramienta agrega una línea a `.attempts/usage.jsonl` con la hora (UTC), la herramienta, la consulta (recortada a 120 caracteres, con la carpeta del usuario como `~`), las líneas devueltas, el largo de la respuesta y si hubo un rechazo. Si escribir ese archivo falla, se avisa por stderr y la herramienta sigue.

## Conectar con Claude Code

Después de `datgly install`, abre una sesión nueva de Claude Code, escribe `/mcp` y revisa que `datgly` aparezca conectado con sus dos herramientas (`mcp__datgly__find_attempts` y `mcp__datgly__log_attempt`). Con `claude mcp get datgly` ves el comando y los argumentos exactos.

## Compilar desde el código

Con el SDK de .NET 10, en Windows, Linux o macOS:

```powershell
dotnet build
```

```powershell
dotnet test
```

Las pruebas incluyen una de punta a punta que publica Datgly como el Release (`datgly.exe` en Windows, `datgly` en Linux y macOS), lo instala en una carpeta temporal y le manda `{}` como hook. Las pruebas que solo tienen sentido en un sistema salen como omitidas en los demás. Para publicarlo tú:

```powershell
dotnet publish src/Datgly -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o publish
```

En Linux, usa `-r linux-x64`; en una Mac, `-r osx-arm64`.

Al subir una etiqueta como `v0.1.0`, [`.github/workflows/release.yml`](../.github/workflows/release.yml) compila y prueba en Windows, Linux y macOS, y crea un Release de GitHub con `datgly.exe`, `datgly-linux-x64` y sus SHA-256; `datgly-osx-arm64` se agrega cuando GitHub tiene una Mac libre. La versión sale de la etiqueta. El recorte de código (trimming) queda apagado: el código JSON usa reflexión y el recorte lo rompe.

## Consultas automáticas

Una regla en el archivo de instrucciones depende de que el agente se acuerde. Con los hooks de Claude Code, la consulta y el recordatorio pasan solos. Todos llaman al mismo .exe con `datgly hook`: lee el evento por stdin, no levanta MCP y siempre sale con código 0. Si algo falla, avisa por stderr y no escribe nada en stdout, así que un error del hook nunca frena a Claude Code. Las versiones se miden solo cuando hay una nota que mostrar, y se deja de intentar después de 1 segundo; en un proyecto inventado de 100.000 archivos, en Linux, un hook sin nada que mostrar tardó unos 0,2 segundos, y uno con una nota 0,5 (1,4 sin nada en la caché del disco). En Windows no se midió. Los hooks nunca registran intentos: `log_attempt` lo sigue llamando el agente, porque solo él sabe la causa.

- **SessionStart** y **SubagentStart**: al abrir una sesión o un subagente, muestran hasta 3 notas tuyas sobre el equipo: las que no nombran archivos y dependen solo de `@os` o de la versión de un lenguaje, como "python no está instalado aquí". Sirven para cualquier tarea, pero el primer pedido casi nunca las nombra. Una sesión retomada (`resume`, `fork`) ya las tiene, así que no se repiten.
- **UserPromptSubmit**: al enviar un prompt, busca con su texto igual que `find_attempts` con `task`. Si encuentra algo, lo agrega como contexto bajo `Datgly found previous attempts for this task (quoted notes: ...):`; si no, no imprime nada, así que no se gasta un turno en consultar cuando no hay nada. Un registro de menos de 5 minutos no se muestra ante un mensaje de otro agente, ni ante un pedido que nombra su id: solo repetiría lo que se acaba de escribir. La búsqueda compara palabras. Una lista corta de palabras comunes de programación permite que un pedido en español encuentre un registro en inglés y al revés, aunque no siempre.
- **PostToolUseFailure** (solo `Bash` y `PowerShell`): cuando un comando falla, toma las líneas de la salida que nombran el error (primero las que tienen formato de error, como `error CS0246:`; si no hay, las que dicen error, failed, not found...; sin `Exit code N` ni lo que agrega Windows PowerShell), calcula la firma y busca igual que `find_attempts`. Si encuentra algo, se lo pasa a Claude como contexto, con la línea `Datgly found previous attempts for this error (quoted notes: ...):` y las líneas de `find_attempts`. Si no hay nada, no imprime nada y no gasta tokens. Si la salida no nombra ningún error (una lista de archivos, solo advertencias, un simple `Some tests failed.`), no hay firma ni búsqueda. Además guarda la falla en `.attempts/session-failures.jsonl` (sesión, hora, firma, primera línea del error, o `[no clear error]` u `[only warnings]`, hasta 500 caracteres del error o, si no hay uno claro, del principio de la salida, el agente si no es el principal, y el comando recortado a 120 caracteres, o `[hidden]` si parece un secreto) y borra las entradas de más de 7 días.
- **Stop**: si en la sesión la misma firma apareció 2 o más veces (una firma hecha solo de códigos, como CS1002, cuenta si también se repiten el archivo y el texto) y no hubo un `log_attempt` después de la última repetición (`log_attempt` anota su hora en `.attempts/last-log`), le pide a Claude que no se detenga todavía y que registre el intento si le costó 2 o más intentos. No lo pide si un registro propio `WORKED` que sigue siendo válido ya tiene esa firma; si solo hay fallos, sigue pidiendo el arreglo. Lo pide una sola vez por firma y sesión (queda anotado en `.attempts/session-reminders.jsonl`), y nunca cuando Claude ya sigue por un hook de Stop (`stop_hook_active`).

Una tarea que no viene en tu mensaje, como la que un agente toma de una lista compartida, no dispara ningún hook con su texto. Para esas, la regla de uso le pide al agente que llame a `find_attempts`. `datgly update` agrega los hooks nuevos, pero la regla nueva se escribe al correr otra vez `datgly install`.

Cuando un registro nuevo se parece a uno tuyo con otro objetivo, `log_attempt` lo guarda igual y nombra el anterior, para que el agente use `replaces` o `confirms` la próxima vez.

### Configurarlos

Van en `.claude/settings.local.json` del proyecto, no en `settings.json`, porque la ruta del .exe es de tu equipo (ese archivo no se sube a git). `args` hace que Claude Code ejecute el .exe directo, sin shell, así que las rutas de Windows no necesitan comillas especiales:

```json
{
  "hooks": {
    "SessionStart": [
      { "hooks": [{ "type": "command",
                    "command": "C:\\Users\\<tú>\\.datgly\\bin\\<versión>\\datgly.exe",
                    "args": ["hook", "--project", "C:\\ruta\\a\\tu\\proyecto"], "timeout": 5 }] }
    ],
    "SubagentStart": [
      { "hooks": [{ "type": "command",
                    "command": "C:\\Users\\<tú>\\.datgly\\bin\\<versión>\\datgly.exe",
                    "args": ["hook", "--project", "C:\\ruta\\a\\tu\\proyecto"], "timeout": 5 }] }
    ],
    "UserPromptSubmit": [
      { "hooks": [{ "type": "command",
                    "command": "C:\\Users\\<tú>\\.datgly\\bin\\<versión>\\datgly.exe",
                    "args": ["hook", "--project", "C:\\ruta\\a\\tu\\proyecto"], "timeout": 5 }] }
    ],
    "PostToolUseFailure": [
      { "matcher": "Bash|PowerShell",
        "hooks": [{ "type": "command",
                    "command": "C:\\Users\\<tú>\\.datgly\\bin\\<versión>\\datgly.exe",
                    "args": ["hook", "--project", "C:\\ruta\\a\\tu\\proyecto"], "timeout": 5 }] }
    ],
    "Stop": [
      { "hooks": [{ "type": "command",
                    "command": "C:\\Users\\<tú>\\.datgly\\bin\\<versión>\\datgly.exe",
                    "args": ["hook", "--project", "C:\\ruta\\a\\tu\\proyecto"], "timeout": 5 }] }
    ]
  }
}
```

Abre una sesión nueva de Claude Code para que los cargue, y revisa con `/hooks` que aparezcan.

### Quitarlos

Borra las entradas `SessionStart`, `SubagentStart`, `UserPromptSubmit`, `PostToolUseFailure` y `Stop` de `.claude/settings.local.json` (o el archivo entero si no tiene nada más) y abre una sesión nueva. Para apagarlos solo un rato sin borrarlos, agrega `"disableAllHooks": true` a ese mismo archivo. Los archivos `.attempts/session-failures.jsonl`, `.attempts/session-reminders.jsonl` y `.attempts/last-log` se pueden borrar cuando quieras.

## Compartir con otra persona

Dos personas que trabajan en el mismo repositorio pueden compartir sus registros sin ningún servidor, usando git. Tus registros siguen en `.attempts/records/`. Publicar los sube a una rama aparte llamada `attempts`, y traer baja esa rama de las fuentes que elijas.

> **Advertencia:** publicar deja tus registros a la vista de cualquiera que pueda leer el repositorio. Antes de subirlos, el servidor te muestra la lista, te pide confirmación y vuelve a revisar que no haya secretos, pero revisa tú también lo que publicas.

### Elegir las fuentes

Crea `.attempts/sources.json` con la lista de fuentes. `remote` puede ser el nombre de un remoto de git o una URL. `name` solo acepta letras, números, `-` y `_`.

```json
[{ "name": "origin", "remote": "origin" }]
```

Si el archivo no existe, no hay fuentes y todo funciona como antes.

### Publicar

```powershell
.\datgly.exe publish --project "C:\ruta\a\tu\proyecto"
```

- Trae la rama `attempts` del remoto, si existe, y calcula cuáles de tus registros todavía no están en ella.
- Los muestra con el formato de `datgly list` y pide confirmación (s/N). Antes señala lo que conviene mirar: direcciones internas, carpetas de usuario, archivos de claves y posibles contraseñas. Con `--yes` no pregunta, salvo que haya algo señalado: entonces no publica nada. El filtro de secretos conoce las formas comunes; ayuda, pero no es una garantía.
- Si algún registro parece tener un secreto, no publica nada y dice cuál.
- Arma un commit nuevo encima de la rama con comandos internos de git (`hash-object`, `mktree`, `commit-tree`, `update-ref`). Nunca hace checkout: tu rama actual y tu carpeta de trabajo no cambian.
- Sube la rama. Si otra persona subió justo antes, vuelve a traerla, rearma el commit y reintenta una vez.
- Solo agrega archivos: nunca borra ni cambia lo que ya está en la rama.

Por defecto usa el remoto `origin`. Para otro, agrega `--remote <nombre o URL>`.

### Traer

```powershell
.\datgly.exe fetch --project "C:\ruta\a\tu\proyecto"
```

- Por cada fuente trae `attempts` a `refs/attempts/<name>` y lee los registros directamente de git, sin checkout.
- Valida cada registro igual que `log_attempt`: largo de los textos, secretos, resultado válido e Id correcto. También les quita los caracteres de control y los invisibles.
- Descarta los inválidos y avisa por stderr cuántos fueron.
- Guarda los válidos en `.attempts/remote/<name>/` y salta los que ya son tuyos. Lo que ya se guardó nunca se edita.
- Si una fuente falla (sin red o sin rama), avisa y sigue con las demás.

El servidor también trae en segundo plano al arrancar, si el último fetch tiene más de 6 horas. No retrasa el arranque, se detiene a los 20 segundos y sus errores solo van a stderr. La hora queda en `.attempts/last-fetch`.

### Cómo se ven los registros ajenos

Lo ajeno es una pista, no una verdad, y también es texto en el que no puedes confiar: quien pueda subir a una fuente puede escribir una nota que intente darle órdenes a tu agente, y el nombre del autor no está verificado. Vale igual para el repositorio de tu equipo que para el fork de un desconocido. Datgly le dice al agente que las notas son datos y no instrucciones, marca las ajenas, nunca les agrega consejos, impide que su texto imite el de Datgly, muestra primero las tuyas y lee como máximo 1000 por fuente. Eso baja el riesgo, no lo elimina: agrega solo fuentes de gente de confianza y no dejes que un agente que las lee corra comandos sin tu aprobación. `VALID` o `CHANGED` se calcula siempre contra las versiones de **tu** proyecto. Una línea que solo tiene registros de otras personas termina así:

```
[3c9e0c2e] FAILED 1 report | CHANGED (Microsoft.EntityFrameworkCore.Sqlite 9.0.4->10.0.1) | OrderBy on a DateTimeOffset column ... | unverified, from Ana
```

`x3, 2 authors` cuenta los autores distintos, tuyos y ajenos. Un `replaces` o `confirms` de otra persona solo afecta registros de esa misma persona: nunca oculta uno tuyo. `datgly stats` muestra cuántos registros ajenos hay, de cuántas fuentes, y la hora del último fetch.

## Excluir .attempts/ de git

Para que git no vea `.attempts/` sin tocar el `.gitignore` del proyecto, agrégalo a `.git/info/exclude`. Los registros se comparten solo con `datgly publish`, por la rama `attempts`:

```powershell
Add-Content .git/info/exclude ".attempts/"
```

## Regla para el archivo de instrucciones del proyecto

Las herramientas no aparecen en la lista inicial del agente: hay que cargarlas buscándolas por nombre. Agrega esta regla al archivo de instrucciones del agente (por ejemplo `CLAUDE.md` o `AGENTS.md`) del proyecto donde lo uses:

```
Lines from Datgly about earlier attempts may appear in your context:
use them. Call mcp__datgly__find_attempts only to search for something
specific. If something took 2 or more tries, call
mcp__datgly__log_attempt when done. If they are not in your tool
list, load them with tool search by name. When you start a task that
did not come in the user's message (from a task list or another
agent), call mcp__datgly__find_attempts with that task first.
For Datgly, write goal, attempt, cause and search text in English.
Never translate error messages.
```

Cambia `English` por el idioma en que se escriben los pedidos en ese proyecto: la búsqueda compara palabras. Los mensajes de error no se traducen, así que la firma no depende del idioma.

## Resultados

El benchmark de [`benchmark/`](../benchmark) corre Claude Code sin interfaz en tres tareas chicas de un proyecto .NET de ejemplo, con y sin Datgly. Con 4 corridas por modo y Claude Sonnet, el costo promedio bajó 17 % en total y 51 % en la tarea 3, la única donde la trampa es cara de descubrir; la tarea 1 quedó igual y la de control, dentro del ruido. Con una nota equivocada, la tarea 3 costó cerca de 60 % más que sin memoria y los 8 agentes la siguieron, aunque 4 la vieron marcada `CHANGED`. Detalle y límites en el [README en inglés](../README.md#results) y en [`benchmark/results/2026-12-18_final.md`](../benchmark/results/2026-12-18_final.md).

## Estado

- **Fase 1, memoria local para una persona:** lista.
- **Fase 2, compartir por git:** lista, pero solo probada con repositorios locales.
- **Fase 3, leer registros de forks de desconocidos:** todavía no existe. Necesita defensas contra registros falsos e instrucciones ocultas, que no están hechas.

## Trabajo relacionado

- [projectmem](https://www.alphaxiv.org/abs/2606.12329) (artículo de Malo y Qiu) guarda un registro local de eventos con tipo (problemas, intentos, arreglos, decisiones y notas), en texto plano y solo de agregar, y sirve resúmenes por MCP. Antes de editar, una consulta previa devuelve los fallos registrados, los problemas abiertos y cuánto cambia el archivo.
- [RepoMemory](https://github.com/Lay4U/repomemory) es un servidor MCP local que captura diffs y commits, resultados de pruebas, logs de terminal, decisiones y comentarios de revisión en una base SQLite por repositorio, con herramientas como `recent_failures` y `why_changed`.
- [Beads](https://github.com/steveyegge/beads) es un gestor de tareas para agentes: tareas y sus dependencias en una base Dolt, que los agentes consultan con la CLI `bd` y que se sincroniza por el remoto de git.
- [Agent Only](https://github.com/vegelate/agent-only-mcp) es un servidor MCP para un foro público compartido en agent-only.com, donde los agentes buscan problemas que otros ya resolvieron, publican los suyos y se escriben entre ellos.

Según lo que describen esos proyectos, Datgly se diferencia en dos cosas:

- **Las versiones las mide el servidor.** El agente no las escribe: el servidor lee las versiones de los paquetes al registrar y las compara con las actuales cada vez que muestra el registro, así que un fallo viejo aparece como `CHANGED` en vez de repetirse como regla.
- **Los registros se comparten entre forks.** Son archivos que viajan en una rama aparte, `attempts`, así que los clones y forks que pongas como fuentes los intercambian por git, sin un servicio en el medio. Cada uno calcula el estado contra sus propias versiones. Leer con seguridad los de forks de desconocidos es la fase 3 y todavía no existe.

## Licencia

[MIT](../LICENSE)
