# Las tres rondas

1. `2026-12-17_completo.md`: la regla pedía `find_attempts` antes de cada cambio; registros en inglés.
2. `2026-12-18_114954.md`: hook `UserPromptSubmit`; registros en inglés, prompts en español.
3. `2026-12-18_123318.md`: hook y registros en español.

USD estimados y turnos, promedio por corrida (2 por modo y tarea).

| Tarea | Modo | USD R1 | USD R2 | USD R3 | Turnos R1 | Turnos R2 | Turnos R3 | Caídas R3 | Pasaron R1 / R2 / R3 |
|---|---|---|---|---|---|---|---|---|---|
| 1 | con | 0.040 | 0.038 | 0.027 | 10 | 9 | 7 | 0 | 2/2, 2/2, 2/2 |
| 1 | sin | 0.028 | 0.031 | 0.038 | 6.5 | 7 | 9 | 1 | 1/2, 1/2, 2/2 |
| 2 (control) | con | 0.061 | 0.053 | 0.060 | 16 | 12.5 | 14 | 0 | 2/2, 2/2, 2/2 |
| 2 (control) | sin | 0.051 | 0.052 | 0.052 | 15 | 14 | 16 | 0 | 2/2, 2/2, 2/2 |
| 3 | con | 0.038 | 0.057 | 0.032 | 9 | 14 | 7.5 | 0 | 2/2, 2/2, 2/2 |
| 3 | sin | 0.060 | 0.072 | 0.072 | 14 | 17 | 19 | 1 | 2/2, 2/2, 2/2 |
| todas | con | 0.046 | 0.049 | 0.040 | 11.7 | 11.8 | 9.5 | 0 | 6/6, 6/6, 6/6 |
| todas | sin | 0.047 | 0.052 | 0.054 | 11.8 | 12.7 | 14.7 | 0.7 | 5/6, 5/6, 6/6 |

## Control (tarea 2): USD con menos sin

| R1 | R2 | R3 |
|---|---|---|
| +0.010 | +0.001 | +0.008 |

En R1 y R3 la semilla no registró nada; en R2 sí, y el hook mostró una línea.
El modo "sin" no cambió entre rondas y su promedio se movió hasta 0.012 USD, así que
estas tres diferencias no se distinguen del ruido.

## La semilla (R3)

| Tarea | Semilla | Una corrida sin memoria | Ahorro por uso posterior |
|---|---|---|---|
| 1 | 0.043 | 0.038 | 0.011 |
| 3 | 0.072 | 0.072 | 0.040 |
