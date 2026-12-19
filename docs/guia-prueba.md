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

En pruebas pequeñas que armamos a propósito, Datgly ayudó. Ahora
queremos saber si también ayuda en el trabajo real de personas
distintas, o si a veces estorba.

Durante la prueba, Datgly cuenta solo en tu computadora:
- cuántas veces le mostró una nota a Claude
- cuántas veces el mismo error volvió a pasar después de esa nota, es
  decir, cuántas veces la nota no sirvió
- cuántas notas nuevas guardó Claude

Al final te pediremos esos números, en qué lenguaje está tu proyecto y
tres respuestas cortas sobre tu experiencia. Nada más.

## Qué necesitas

- Una cuenta de GitHub. Es gratis: si no tienes una, créala en
  https://github.com/signup. Pásale tu nombre de usuario a quien te
  invitó, para que te dé acceso.
- Una computadora con Windows 10 u 11. Por ahora no funciona en Mac ni en
  Linux.
- Un plan de pago de Claude que incluya Claude Code, como Pro o superior.
- Claude Code instalado. Para instalarlo, abre PowerShell y pega:

  ```powershell
  irm https://claude.ai/install.ps1 | iex
  ```

  También puedes usar la pestaña Code de la app de escritorio de Claude.
- Una carpeta donde programes con Claude Code: un proyecto tuyo o el
  proyecto de práctica que te puede pasar quien te invitó.
- Git, recomendado pero no obligatorio. Sin git, las notas no guardan
  quién las escribió.

No necesitas saber programar a fondo: basta con pedirle cosas a Claude
Code en esa carpeta, como ya lo haces.

## Entrar al repositorio

Datgly está en un repositorio privado de GitHub: solo lo pueden ver las
personas invitadas. Antes de descargarlo tienes que aceptar la
invitación.

1. Busca la invitación. GitHub te manda un correo con el asunto
   "invited you to collaborate" en el correo de tu cuenta de GitHub. Si
   no lo encuentras, revisa la carpeta de spam, o entra directo a
   https://github.com/DataV24/datgly/invitations con tu cuenta abierta.
2. Acéptala. Presiona el botón "Accept invitation". La invitación vence
   a los 7 días: si ya venció, pídele a quien te invitó que te mande otra.
3. Comprueba que entraste. Abre https://github.com/DataV24/datgly. Si
   ves los archivos del proyecto, ya tienes acceso. Si ves "404" o "Page
   not found", es que no iniciaste sesión en GitHub en ese navegador o
   todavía no aceptaste la invitación.

Por ser privado, todos los enlaces de esta guía a GitHub solo funcionan
con tu sesión de GitHub abierta.

## Instalarlo

1. Descarga Datgly. Con tu sesión de GitHub abierta, entra a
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
   entiendes, cópialo y mándaselo a quien te invitó.

   Si solo usas la app de escritorio de Claude, Datgly guarda su
   configuración en un archivo .mcp.json de tu proyecto. La primera vez
   que abras Claude Code ahí, puede preguntarte si apruebas el servidor
   "datgly": apruébalo.
6. Abre una sesión nueva de Claude Code en esa carpeta. Si ya tenías una
   abierta, ciérrala primero.
7. Compruébalo. Pídele a Claude Code:

   ```
   Llama a find_attempts con la tarea "prueba" y dime qué responde.
   ```

   Si responde "0 attempts.", Datgly está funcionando: todavía no hay
   notas, así que es lo normal. Si Claude dice que no tiene esa
   herramienta, cierra Claude Code por completo, vuelve a abrirlo y
   repite este paso. Si sigue sin funcionar, escribe /mcp en Claude Code
   y mándale a quien te invitó lo que aparece junto a "datgly".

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

## Durante la prueba y al terminar

Durante una o dos semanas, usa Claude Code en ese proyecto como siempre.
No tienes que hacer nada especial. Si Claude menciona una nota de Datgly,
fíjate si te ayudó o si te estorbó.

En cuanto al costo, en nuestras pruebas Datgly gastó más o menos lo mismo
que trabajar sin él, y en los problemas difíciles ahorró. Usa tu plan de
Claude como cualquier otra sesión.

Al terminar:
1. Abre PowerShell en C:\datgly, como en la instalación, y pega este
   comando con la ruta de tu proyecto:

   ```powershell
   .\datgly.exe stats --project "C:\ruta\de\tu\proyecto"
   ```

2. Copia todo lo que muestre. Está en inglés y son solo números. Se ve
   más o menos así (tus números serán otros):

   ```
   Datgly 0.2.0
   records: 3 (worked 2, partial 0, failed 1)
   find_attempts calls: 4 (with results: 1)
   log_attempt calls: 3
   rejections: 0
   average responseChars: 120.5
   hook prompts seen: 57 (with results: 6)
   hook failures seen: 12 (with results: 2)
   stop reminders: 2 (followed by log_attempt: 1)
   hook warnings: 5 (did not prevent the failure: 1, no repeat: 4, no signal: 0)
   records shown more than once: 1
   remote records: 0
   last fetch: never
   ```

   Si dice "records: 0" y "hook prompts seen: 0", revisa que pusiste la
   ruta correcta del proyecto.
3. Envíale a quien te invitó, por el medio que te haya indicado (correo
   o mensaje), un solo mensaje con:
   - el texto completo de stats, pegado tal cual;
   - en qué lenguaje está tu proyecto (por ejemplo C#, JavaScript o
     Python);
   - tus respuestas a estas tres preguntas:
     - ¿Alguna nota de Datgly te ayudó? ¿En qué?
     - ¿Alguna nota estorbó o estaba equivocada?
     - ¿Algo falló o fue confuso al instalarlo o al usarlo?

   No hace falta que mandes tu código ni la carpeta .attempts.

## Tu privacidad y cómo quitarlo

Datgly no se conecta a internet y no envía nada a nadie. Lo único que
compartes es el texto de stats que tú copias, y ese texto solo tiene
números, no tu código.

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
