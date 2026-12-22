# Datgly: guía para participar en la prueba

## Qué es Datgly

Datgly es una libreta de notas para Claude Code. Cuando Claude se
equivoca o tarda en resolver algo en tu proyecto, anota qué intentó, qué
falló y qué lo arregló. La próxima vez que aparezca el mismo problema,
Datgly le muestra esa nota para que no vuelva a tropezar con lo mismo.

Las notas recuerdan también con qué versiones de los programas pasó el
problema. Si esas versiones cambian, la nota avisa que vale la pena
volver a intentarlo.

Solo funciona en Claude Code, cuando programas con Claude en una carpeta
de tu computadora. No funciona en el chat normal de Claude, en la web o
en la app.

## Qué queremos averiguar

Queremos saber si Datgly ayuda, estorba o da igual en el trabajo real
de personas distintas. Cualquiera de las tres respuestas nos sirve.

Durante la prueba, Datgly cuenta solo en tu computadora:
- cuántas veces le mostró una nota a Claude
- cuántas veces el mismo error volvió a pasar después de esa nota, es
  decir, cuántas veces la nota no sirvió
- cuántas notas nuevas guardó Claude

Al final te pediremos esos números, en qué lenguaje está tu proyecto y
tres respuestas cortas sobre tu experiencia. Nada más.

## Qué necesitas

- Una computadora con Windows 10 u 11, o con Linux o Mac (M1 o
  posterior) siguiendo la sección de [Linux](README.es.md#linux) o de
  [Mac](README.es.md#mac) del README en español.
- Un plan de pago de Claude que incluya Claude Code, como Pro o superior.
- Claude Code, de una de estas dos formas:
  - En la terminal. Para instalarlo, abre PowerShell y pega:

    ```powershell
    irm https://claude.ai/install.ps1 | iex
    ```

  - En la app de escritorio de Claude, en la pestaña Code. No necesitas
    instalar nada más: Datgly se instala igual, con un solo comando en
    PowerShell, y después ya no usas la terminal.
- Una carpeta donde programes con Claude Code: un proyecto tuyo en el
  que vayas a trabajar estas semanas.
- Git, recomendado pero no obligatorio. Sin git, las notas no guardan
  quién las escribió.

No necesitas saber programar a fondo: basta con pedirle cosas a Claude
Code en esa carpeta, como ya lo haces.

## Instalarlo

1. Descarga Datgly. Entra a
   https://github.com/DataV24/datgly/releases/latest. En la sección
   Assets, baja datgly.exe (el archivo datgly.exe.sha256 no lo necesitas).
   Si el navegador dice que el archivo no se descarga con frecuencia,
   elige conservarlo. Guárdalo en una carpeta fácil de encontrar, por
   ejemplo C:\datgly, y no lo borres: lo vas a usar otra vez al terminar.
2. Desbloquéalo. Windows marca los archivos que vienen de internet. Haz
   clic derecho en datgly.exe, elige Propiedades, marca Desbloquear y
   presiona Aceptar. Si no aparece esa casilla, no hace falta.
3. Copia la ruta de tu proyecto. En el Explorador de archivos, haz clic
   derecho en la carpeta de tu proyecto y elige Copiar como ruta.
4. Abre PowerShell donde está Datgly. Abre la carpeta C:\datgly, escribe
   powershell en la barra de direcciones de arriba y presiona Enter.
5. Instálalo en tu proyecto. Pega este comando, cambia la ruta por la que
   copiaste y presiona Enter:

   ```powershell
   .\datgly.exe install --project "C:\ruta\de\tu\proyecto" --language es
   ```

   `--language es` hace que las notas se escriban en español. Usa el
   idioma en que le escribes a Claude: si le escribes en inglés, pon
   `--language en`.

   Datgly va diciendo qué hizo y termina con una línea que empieza con
   "Listo. Abre una sesión nueva de Claude Code...". Si en cambio dice
   "No se cambió nada", lee el mensaje: explica qué falta. Si no lo
   entiendes, cópialo y pégalo en el formulario de la prueba (ver
   [Cómo enviar tus datos](#cómo-enviar-tus-datos)).

   Si solo usas la app de escritorio, es normal que diga "No encontré
   claude en el PATH, así que el servidor MCP 'datgly' quedó en
   ...\.mcp.json". Eso no es un error: Datgly guarda su configuración en
   un archivo .mcp.json dentro de tu proyecto, y la app la lee de ahí.
6. Abre una sesión nueva de Claude Code en esa carpeta. Si ya tenías una
   abierta ahí, ciérrala primero, porque Datgly solo se carga al empezar
   una sesión.
   - En la terminal: abre PowerShell en la carpeta de tu proyecto (como
     en el paso 4, pero en esa carpeta) y escribe `claude`.
   - En la app de escritorio: abre la pestaña Code. Junto al cuadro donde
     escribes está el selector de carpeta: haz clic, elige "Open a
     folder" (o la carpeta, si ya aparece en las recientes) y selecciona
     la carpeta de tu proyecto. Escribe tu pedido y presiona Enter para
     empezar la sesión.

   La primera vez, Claude Code puede preguntarte si confías en la
   carpeta o si apruebas el servidor "datgly". Acepta las dos cosas: es
   el programa que acabas de instalar.
7. Compruébalo. Pídele a Claude Code:

   ```
   Llama a find_attempts con la tarea "prueba" y dime qué responde.
   ```

   Si responde "0 attempts.", Datgly está funcionando: todavía no hay
   notas, así que es lo normal. Si Claude dice que no tiene esa
   herramienta:
   - Revisa que la sesión esté abierta en la carpeta de tu proyecto, no
     en otra.
   - Cierra Claude Code por completo (la terminal o la app entera), vuelve a abrirlo,
     empieza una sesión nueva en esa carpeta y repite este paso.
   - Si sigue sin funcionar, pega en el formulario de la prueba el texto
     completo que te mostró el comando install. Si usas la terminal,
     escribe también /mcp y copia lo que aparece junto a "datgly".

## Cómo funciona

Datgly es un programa pequeño que Claude Code abre solo en tu computadora
cuando empiezas una sesión. Se comunican directamente por MCP, un
estándar que permite a Claude usar herramientas. No hay ningún servidor
en internet de por medio: todo pasa en tu computadora.

Datgly actúa en tres momentos:
1. Cuando le mandas un mensaje a Claude, busca notas relacionadas. Si
   encuentra alguna, se la da a Claude junto con tu mensaje. Si no
   encuentra nada, no hace nada.
2. Cuando un comando falla, revisa si ese mismo error ya pasó antes. Si
   hay una nota, Claude la ve en ese momento.
3. Cuando Claude termina, si el mismo error se repitió dos o más veces, le
   recuerda una vez que anote lo que aprendió. Las notas siempre las
   escribe Claude, porque solo él sabe cuál fue la causa.

Para no llenar a Claude de información, Datgly le muestra como máximo
tres líneas. Las notas se guardan en una carpeta llamada .attempts,
dentro de tu proyecto.

Las notas también guardan las versiones de los paquetes de tu proyecto.
Datgly las lee de estos archivos: proyectos .NET (.csproj y
Directory.Packages.props), Dart y Flutter (pubspec.lock), JavaScript
(package-lock.json, pnpm-lock.yaml o yarn.lock), Python (uv.lock,
poetry.lock, Pipfile.lock o requirements.txt con versiones fijas), Rust
(Cargo.lock) y PHP (composer.lock). Si tu proyecto usa otro lenguaje, o
no tiene esos archivos, Datgly funciona igual, solo que no puede avisar
cuando cambian las versiones.

## Durante la prueba

Durante una o dos semanas, usa Claude Code en ese proyecto como siempre.
No tienes que hacer nada especial. Cuando Claude use una nota de Datgly,
te lo dirá en una frase. Fíjate si esa nota te ayudó, te estorbó o dio
igual.

Usa tu plan de Claude como en cualquier otra sesión.

Anota la fecha en que instalaste Datgly: te la vamos a preguntar al
final.

## Dónde quedan los datos

Todo lo que Datgly cuenta se queda en tu computadora, dentro de la
carpeta .attempts de tu proyecto:
- .attempts\records: las notas que escribió Claude, un archivo por nota.
- .attempts\usage.jsonl: una línea por cada vez que Datgly buscó o
  guardó una nota.
- .attempts\session-failures.jsonl y .attempts\session-reminders.jsonl:
  los errores que vio y los recordatorios que le dio a Claude.

No tienes que abrir ni enviar esos archivos. Pueden incluir partes de
tus pedidos y nombres de tus archivos. El comando stats los lee y te
muestra solo los totales, que es lo único que necesitamos.

## Cómo enviar tus datos

Al terminar:
1. Abre PowerShell en C:\datgly, como en la instalación, y pega este
   comando con la ruta de tu proyecto:

   ```powershell
   .\datgly.exe stats --project "C:\ruta\de\tu\proyecto"
   ```

2. Copia todo lo que muestre. Está en inglés y son solo números. Se ve
   más o menos así (tus números serán otros):

   ```
   Datgly 0.2.1
   records: 3 (worked: 2, partial: 0, failed: 1)
   find_attempts calls: 4 (with results: 1)
   log_attempt calls: 3
   rejections: 0
   average responseChars: 120.5
   records shown: 9 (valid: 6, changed: 1, not measured: 0, no version check: 2)
   hook prompts seen: 57 (with results: 6)
   hook prompts by origin: 57 (person: 40, teammate: 0, session: 0, system: 17)
   hook prompts with results by origin: 6 (person: 5, teammate: 0, session: 0, system: 1)
   hook failures seen: 12 (with results: 2)
   hook failures of subagents and teammates: 3 (agents: 1)
   failed commands without a clear error: 3 (only warnings: 1)
   stop reminders: 2 (followed by log_attempt: 1)
   hook warnings: 5 (did not prevent the failure: 1, no repeat: 4, no signal: 0)
   failures without warning: 8 (repeated later: 3)
   records shown more than once: 1
   remote records: 0
   last fetch: never
   ```

   Si dice "records: 0" y "hook prompts seen: 0", revisa que pusiste la
   ruta correcta del proyecto.
3. Abre el formulario de la prueba: https://forms.gle/addfQ8fXesQNxWih7

   Ahí pegas el texto de stats tal cual y respondes unas preguntas
   cortas: en qué lenguaje está tu proyecto, cuándo instalaste Datgly, y
   si alguna nota te ayudó, estorbó o algo falló. Toma unos 5 minutos.

   No envíes tu código ni la carpeta .attempts.

Si algo falla durante la prueba, también puedes usar ese formulario en
cualquier momento: pega el mensaje de error y cuenta qué pasó.

## Tu privacidad y cómo quitarlo

Datgly no se conecta a internet y no envía nada a nadie. Lo único que
compartes es lo que tú escribes en el formulario: el texto de stats, que
solo tiene números, y tus respuestas. Nunca tu código.

Al instalarlo, Datgly agrega a tu proyecto la carpeta .attempts con las
notas, y dos archivos de configuración para Claude Code: CLAUDE.local.md
y .claude/settings.local.json, y a veces un tercero, .mcp.json. Si usas
git, ninguno de ellos se sube a tu repositorio. Las notas rechazan
textos que parezcan contraseñas o claves.

Además, Datgly se copia a la carpeta .datgly dentro de tu carpeta de
usuario (C:\Users\tu-usuario\.datgly). Desde ahí lo abre Claude Code.

Para quitarlo, abre PowerShell en C:\datgly y pega:

```powershell
.\datgly.exe uninstall --project "C:\ruta\de\tu\proyecto"
```

Eso deshace la instalación y termina con "Desinstalado de ...". Deja la
carpeta .attempts por si quieres conservar las notas; si no las quieres,
bórrala. Después puedes borrar también C:\datgly y la carpeta .datgly
de tu carpeta de usuario.
