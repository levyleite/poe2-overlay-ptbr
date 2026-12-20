# ADR-002: Modo conforme (regras de overlay/macro da GGG)

GGG Developer Docs: macros must be invoked manually; reading the screen or clipboard "may only be performed once per manual key press"; each invocation may perform only one action that interacts with the game.

**Regras do código:**
1. Uma tecla/botão manual → **uma** ação no jogo (um Ctrl+Alt+C ou uma captura de tela) → **uma** leitura.
2. Só `HotkeyRouter` (App) chama `ClipboardCapture.CaptureOnce` / `SendInput`. Captura de tela (M2) segue a mesma regra.
3. Nenhum timer, watcher de arquivo ou leitura de tela dispara captura. Timers só existem para: esconder o tooltip, atualizar preços via API web (poe.ninja).
4. O hook de mouse só escuta; ignora input injetado (`LLMHF_INJECTED`) para que o nosso SendInput nunca dispare outra captura.
5. Sem leitura de memória, injeção, hooks DirectX ou modificação de arquivos do jogo.
6. Sem modo "hover automático". Não implementar `UnsafeAutoHover`.

`tests/Poe2Overlay.Pricing.Tests/ComplianceArchitectureTests.cs` falha se as regras 2–4 forem quebradas.
