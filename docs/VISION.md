VISIÓN (para que entiendas las decisiones; NO construyas todo esto ahora)
- El problema: cuando varias personas trabajan con agentes de IA en un
  mismo proyecto o en sus forks, cada agente prueba a ciegas y repite
  intentos que otro ya sabe que fallan. Se pierden tokens y tiempo.
- La idea: una memoria de intentos que los agentes consultan antes de
  cambiar algo y alimentan al terminar.
- Principio 1: un fallo nunca es absoluto. Se guarda con las versiones en
  que ocurrió; si cambian, se puede volver a intentar.
- Principio 2: el agente nombra, el servidor mide. Versiones, commit,
  autor y firma del error los pone el servidor, nunca el agente.
- Principio 3: eficiencia. Consultar debe costar pocos tokens: máximo 3
  líneas, "0 attempts." si no hay nada, y nunca volcar toda la memoria en
  el contexto del agente.
- Fases:
  1. Local, una persona. ES ESTE SPRINT.
  2. Compartir en un repo entre dos personas, publicando los registros en
     una rama git aparte llamada attempts.
  3. Leer registros de forks de desconocidos, con defensas contra
     registros falsos e instrucciones escondidas. Quizás un teléfono viejo
     como agregador.
- Por eso cada registro es un archivo JSON propio que nunca se edita (git
  lo sincroniza sin conflictos), los textos son cortos y se filtran
  secretos. No cambies esas decisiones sin preguntarme.
