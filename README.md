# Poe2 Overlay pt-BR

Price check com um clique para Path of Exile 2 no cliente em português (também funciona em inglês).
Passe o mouse sobre o item e aperte o **botão lateral do mouse (XButton1)**: o app envia um Ctrl+Alt+C, lê o item, traduz pt→en e mostra o preço do poe.ninja ao lado do cursor.

> This product isn't affiliated with or endorsed by Grinding Gear Games in any way.

## Requisitos
- Windows 10/11, .NET 8 SDK
- Jogo em **Janela** ou **Tela cheia em janela** (tela cheia exclusiva esconde o overlay)
- Se o jogo roda como administrador, rode o overlay como administrador também

## Rodar
```
dotnet build Poe2Overlay.sln
src\Poe2Overlay.App\bin\Debug\net8.0-windows10.0.19041.0\Poe2Overlay.exe
```
Fica na bandeja do sistema (ícone "i"). Menu: atualizar preços, testar com o texto do clipboard, abrir configurações, logs.

Configurações: `%APPDATA%\Poe2OverlayPtBr\settings.json` (reinicie o app após editar):
- `MouseButton`: `XButton1` | `XButton2` | `None`; `KeyboardHotkey`: ex. `"Alt+D"`
- `League`: `auto` (liga atual do poe.ninja) ou o id exato, ex. `"HC Conquerors of Wraeclast"`
- `SaveCaptures`: `true` salva cada texto copiado em `%APPDATA%\Poe2OverlayPtBr\captures` (use como fixtures de teste)

## Modo inventário (Ctrl+Shift+D)
Com o inventário aberto, **Ctrl+Shift+D** tira **um** print da grade (12×5), reconhece os itens 1×1 pelo ícone oficial,
lê o tamanho da pilha e escreve o preço em cima de cada quadradinho, com o total no topo. Ctrl+Shift+D de novo fecha.
- Os 3 itens mais valiosos ficam destacados. Divine, Exalted e Chaos Orb normais mostram preço e entram no total, mas não no destaque.
- 1920×1080 já vem calibrado. Outra resolução, ou preços desalinhados: bandeja → **Calibrar inventário**
  (mouse no centro do quadrado superior esquerdo → tecla; no inferior direito → tecla).
- Com o **baú** aberto, o mesmo print lê também a aba atual: normal (12×12) ou especial (moedas, Ritual, Abismo etc.,
  achadas pelo fundo azul de cada quadradinho com item). Um clique fecha, porque trocar de aba deixa os preços velhos. Aba quad (24×24) ainda não é confiável.
- Itens que dividem o mesmo ícone (Exalted / Greater / Perfect, níveis de gema bruta) mostram o preço do mais barato com "+".
- Equipamentos, joias, waystones e itens grandes não são precificados neste modo (use Ctrl+D no item).
- Cada leitura fica salva em `%APPDATA%\Poe2OverlayPtBr\scans` (`SaveScans`) para ajustar o reconhecimento.

## Waystones (Ctrl+D)
No Ctrl+D em um waystone mágico ou raro aparecem o **perigo** (pelos mods), o **drop** (soma do próprio jogo: Item Rarity, Monster Rarity,
Monster Effectiveness, Pack Size), a chance de outros waystones, os revives e o preço de waystones com drop parecido no trade.
O perigo é uma estimativa nossa e não conhece a sua build.

## Filtro em massa de waystones e tablets (Ctrl+G)
O jogo só mostra os mods com o mouse em cima do item, e a regra é uma leitura por tecla; por isso o app não lê o baú inteiro. Em vez disso:
1. Aperte Ctrl+G: o filtro vai para o clipboard (cada aperto troca: bons sem mod mortal → bons mesmo perigosos → perigosos).
2. Clique na busca do baú ("Highlight Items") e aperte Ctrl+V: o jogo acende todos os que passam.
- Só com o jogo em inglês. Itens não identificados não aparecem.
- "Mod mortal" = menos resistência máxima, mapa tomado pelo Abyss, Marked for Death, ficar lento a cada skill, Abyss mais forte a cada fosso.

## Tablets (Ctrl+D)
No Ctrl+D em um tablet mágico ou raro, além do preço de parecidos no trade, aparece a avaliação dos mods: **perigo**, **drop de moedas**,
**drop bom** (Omens, Essences, Waystones etc.) e ouro.
- A lista de mods é a do 1.0 (poe2db); os pesos são uma estimativa nossa, guiada pelo texto dos mods e pelo guia de tablets da Maxroll. Não são taxas de drop.
- Conta só o tablet: o waystone, os outros tablets e a sua build também mudam o perigo.
- Mod desconhecido é avisado no painel. Tablets únicos mostram só o preço.

## Recompensas do Expedition, do Ritual e do War Spoils (Ctrl+Shift+E)
Com o painel "Runeshape Combinations" (Expedition) ou a janela "Favours" (Ritual) ou "War Spoils" aberta, a mesma tecla tira **um** print,
descobre qual delas está aberta e escreve o preço nas recompensas, destacando a melhor. Um clique, Esc ou a tecla de novo fecha.
- Gemas prontas ("Skill: ...", "Support: ...") não estão no poe.ninja: o preço vem do site oficial de trade, uma busca por gema,
  e aparece aos poucos com "~". Fica guardado por 6 horas. "Verisium Pile" mostra o preço de cada unidade.
- No Ritual e no War Spoils entram os itens 1×1 (omens, moedas etc.) e os **únicos** de qualquer tamanho, reconhecidos pela imagem.
  O preço do único é o da base normal, não corrompida; os valores dos mods não entram na conta (use Ctrl+D no item). Raros e mágicos: Ctrl+D.
- Se a grade do Ritual não for encontrada na sua resolução, ajuste `RitualGrid` no `settings.json` (`Left`, `Top`, `CellWidth`, `CellHeight`, `Columns` 12, `Rows` 10).

## Ferramenta de linha de comando (sem o jogo)
```
poe2ov leagues
poe2ov price item.txt        # texto salvo do Ctrl+Alt+C
poe2ov ocr print.png pt-BR   # spike do OCR (M2)
poe2ov scan print.png 1269.75 590 52.75 52.6   # modo inventário num print salvo
```
(`tools\Poe2Overlay.Cli\bin\Debug\net8.0-windows10.0.19041.0\poe2ov.exe`)

## O que está pronto (M0 + M1)
- Preço de moedas, runas, essências, Expedition, gemas brutas, omens, fragmentos etc. (unidade e pilha) e de únicos
- Raros/mágicos: identificados, sem preço (trade2 opt-in é o M1.5)
- Testes: `dotnet test` (parser pt/en, tradução, preços gravados, regras do ADR-002)

## Dados
`src/Poe2Overlay.Data/ee2` vem do [Exiled Exchange 2](https://github.com/Kvan7/Exiled-Exchange-2) (MIT, ver `LICENSE-EE2.txt`). Atualize com `tools\sync-ee2-data.ps1`.
`src/Poe2Overlay.Data/unique-icons.tsv` (imagem e tamanho de cada único) vem do poe.ninja e do Exiled Exchange 2. Atualize com `tools\sync-unique-icons.ps1` quando o jogo ganhar únicos novos.

Veja `docs/ADR-001-stack.md` e `docs/ADR-002-modo-conforme.md`.
