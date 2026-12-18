# Antes y después del hook de prompt

Antes: `2026-12-17_completo.md` (la regla pedía `find_attempts` antes de cada cambio).
Después: `2026-12-18_114954.md` (hook `UserPromptSubmit`). USD estimados, promedio por corrida.

| Tarea | Modo | USD antes | USD después | Turnos antes | Turnos después | Pasaron antes | Pasaron después |
|---|---|---|---|---|---|---|---|
| 1 | con | 0.040 | 0.038 | 10 | 9 | 2/2 | 2/2 |
| 1 | sin | 0.028 | 0.031 | 6.5 | 7 | 1/2 | 1/2 |
| 2 (control) | con | 0.061 | 0.053 | 16 | 12.5 | 2/2 | 2/2 |
| 2 (control) | sin | 0.051 | 0.052 | 15 | 14 | 2/2 | 2/2 |
| 3 | con | 0.038 | 0.057 | 9 | 14 | 2/2 | 2/2 |
| 3 | sin | 0.060 | 0.072 | 14 | 17 | 2/2 | 2/2 |
| todas | con | 0.046 | 0.049 | 11.7 | 11.8 | 6/6 | 6/6 |
| todas | sin | 0.047 | 0.052 | 11.8 | 12.7 | 5/6 | 5/6 |

## Costo fijo (tarea 2, el control): con menos sin

| | USD | Turnos |
|---|---|---|
| Antes | +0.010 | +1 |
| Después | +0.001 | -1.5 |

En la corrida de después la semilla sí registró algo, así que el hook mostró una línea en las dos corridas "con".

## Avisos al enviar el prompt

Tareas 1 y 3: 0 de 4 corridas. Los registros están en inglés y los prompts en español.
Tarea 2: 2 de 2.

El modo "sin" no cambió entre las dos rondas y su costo se movió hasta 0.012 USD: diferencias de ese tamaño son ruido.
