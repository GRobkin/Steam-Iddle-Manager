# Steam Idle Manager

[Español](README.md) · [English](README.en.md) · **Português**

[![Versão](https://img.shields.io/badge/vers%C3%A3o-0.2.0-blue)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![Plataforma](https://img.shields.io/badge/plataforma-Windows%2010%2F11%20x64-0078D6)](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest)
[![.NET](https://img.shields.io/badge/.NET-8-512BD4)](https://dotnet.microsoft.com/)
[![Estado](https://img.shields.io/badge/estado-beta-orange)](#versão-beta)
[![Licença](https://img.shields.io/badge/licen%C3%A7a-MIT-green)](LICENSE)

Programa para Windows que joga seus jogos da Steam sem abri-los (idle), para somar horas e ganhar cartas colecionáveis. Também vende suas cartas na hora, transforma em gemas as que não podem ser vendidas e oculta ou mostra o que você está jogando no seu perfil.

**[⬇ Baixar SteamIdleManager.exe](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe)** (Windows 10/11, 64 bits, não precisa instalar)

<!-- captura de tela -->

## O que faz

- Soma horas nos jogos que você escolher, sem instalar nem abrir os jogos.
- Pega as cartas que ainda faltam cair, rodando ao mesmo tempo todos os jogos com cartas.
- Vende cartas e skins cinzas do CS2 pela melhor oferta de compra, para que a venda seja na hora.
- Transforma em gemas as cartas que não podem ser vendidas.
- Em espanhol, inglês e português.
- Oculta ou mostra "Detalhes de jogos" e "Tempo de jogo" do seu perfil, sem mexer no resto da privacidade.
- Conecta direto à Steam como mais um cliente. Não usa `steam_api.dll` nem precisa do jogo instalado.

## Download

1. Baixe o [`SteamIdleManager.exe`](https://github.com/GRobkin/Steam-Iddle-Manager/releases/latest/download/SteamIdleManager.exe) da última versão. As versões anteriores estão em [Releases](https://github.com/GRobkin/Steam-Iddle-Manager/releases).
2. Salve em uma pasta onde você tenha permissão de escrita, por exemplo a Área de Trabalho ou uma pasta sua (não em `Arquivos de Programas`). O programa salva ali a sessão e o idioma.
3. Abra. Não precisa instalar nada.

Requisitos: Windows 10 ou 11 de 64 bits. O `.exe` tem uns 71 MB e já traz tudo o que precisa: não é necessário ter .NET, a Steam aberta nem os jogos instalados.

### Se o Windows mostrar "O Windows protegeu o computador"

É normal: o `.exe` não tem assinatura digital (o certificado é pago) e é um programa novo, então o Windows SmartScreen ainda não o conhece. Para abrir, clique em **Mais informações** e depois em **Executar assim mesmo**. Só acontece na primeira vez.

Pelo mesmo motivo, algum antivírus pode marcá-lo como suspeito. O código completo está neste repositório para que qualquer pessoa possa revisá-lo ou compilá-lo por conta própria (veja [Compilar a partir do código](#compilar-a-partir-do-código)).

Na primeira vez, pode demorar alguns segundos a mais para abrir, porque descompacta alguns arquivos internos. Depois abre normalmente.

## Uso

### Entrar

Há duas formas:

- **Usuário, senha e Steam Guard.** Depois da senha, digite o código que aparece no app da Steam no celular ou o que chega no seu e-mail. Se estiver errado, o programa avisa e pede outro.
- **Código QR.** Escaneie o QR com o app da Steam no celular. Não precisa digitar a senha. Se o código expirar, outro é gerado sozinho.

A caixa **Lembrar sessão** vem marcada por padrão. Com ela ativada, o login não é pedido toda vez que você abre o programa.

### Privacidade

Com **Ocultar meu jogo**, os outros veem você Online, mas não o que está jogando nem suas horas. **Mostrar (público)** deixa tudo visível de novo. O programa só muda "Detalhes de jogos" e "Tempo de jogo".

### Emular jogos (idle)

A tabela mostra sua biblioteca com estas colunas:

| Coluna | O que mostra | Como ordenar |
|---|---|---|
| (caixa) | Marca o jogo para o idle. Clicar em qualquer parte da linha também marca. | |
| Ícone | Ícone do jogo | |
| JOGO | Nome | A-Z no primeiro clique |
| APPID | Número do app na Steam | |
| HORAS | Horas totais jogadas | Do maior para o menor no primeiro clique |
| CARTAS | Cartas que ainda podem cair | Do maior para o menor no primeiro clique |
| ESTADO | Rodando ou Parado | |

Clique no cabeçalho de uma coluna para ordenar. Outro clique inverte a ordem.

Botões principais:

- **Marcar todos** e **Desmarcar todos**.
- **Iniciar**: inicia os jogos marcados.
- **Parar**: para o idle.
- **Iniciar só com cartas**: roda juntos todos os jogos com cartas para cair (até 32, primeiro os que têm mais cartas). Quando um jogo termina suas cartas, o próximo entra no lugar. Quando não sobra nenhum, para sozinho.
- **Atualizar**: lê de novo jogos, horas e cartas.

As cartas se atualizam sozinhas a cada 10 minutos e também quando a Steam avisa que chegou algo novo no inventário, então uma carta que cai aparece descontada em poucos segundos.

A busca filtra por nome ou por AppID.

A barra de status mostra a conexão com a Steam, o que o idle está fazendo e quantas cartas faltam cair.

### Vender cartas e skins cinzas

O botão **$ Vender**, na barra de cima, abre a janela de venda. Ela lê seu inventário (cartas, cartas brilhantes e skins cinzas do CS2) e busca sozinha as ofertas de compra de cada item. Enquanto busca, você já pode vender o que tem preço.

| Coluna | O que mostra |
|---|---|
| OFERTA | O que o comprador paga |
| VOCÊ RECEBE | O que fica com você depois das taxas da Steam |
| GEMAS | Gemas que as cartas que não podem ser vendidas dão |
| ESTADO | Se vende na hora, se é melhor virar gemas, ou como foi a venda |

- **Marcar vendáveis** e **Vender marcados**: anuncia cada item pelo preço que um comprador já oferece, então vende na hora. Depois é preciso confirmar as vendas no app da Steam no celular (Confirmações → Confirmar tudo).
- **Marcar para gemas** e **Transformar em gemas**: transforma as cartas que não podem ser vendidas (não estão no Mercado ou valem menos que o mínimo da sua moeda). Não dá para desfazer. Com 1.000 gemas você monta um Saco de gemas e pode vendê-lo.
- **Retirar anúncios**: retira todos os seus anúncios ativos do Mercado. Os itens voltam ao inventário e podem ser anunciados de novo.

A janela usa a moeda da carteira da sua conta Steam, com o mínimo e as taxas dela. Em moedas sem centavos, como o peso uruguaio, a Steam arredonda as ofertas para cima, então o programa anuncia um passo abaixo para a venda sair. Os itens que valem menos que o mínimo da sua moeda não vendem na hora.

### Idioma

O botão com o globo, no canto superior direito, troca entre espanhol, inglês e português na hora. Na primeira vez, usa o idioma do Windows. A escolha fica salva em `settings.json`, ao lado do `.exe`.

## Limites e avisos

- A Steam aceita **até 32 jogos ao mesmo tempo**. Se você marcar mais, os 32 primeiros são iniciados.
- Só dá para "jogar" de um lugar por vez. Se você abrir um jogo em outro PC, o idle pausa sozinho e volta quando você fechar esse jogo.
- O botão **–** manda o programa para a bandeja, ao lado do relógio, e o idle continua. Para abrir de novo, clique no ícone. O **✕** fecha o programa de vez (antes pede confirmação) e para o idle.
- As cartas são lidas da página de insígnias da Steam, porque não há uma API para isso. Se a Steam mudar essa página, essa parte pode parar de funcionar.
- A venda usa as consultas internas da página do Mercado da Steam, que também não tem API pública. Se a Steam mudar, a venda pode parar de funcionar até o programa ser atualizado. Se a Steam frear as consultas por um tempo, a janela espera sozinha e continua.

## Segurança e dados

- A senha é enviada só para os servidores da Steam. O programa não a guarda.
- Com **Lembrar sessão** ativada, um token é salvo em `sesion.dat`, ao lado do `.exe`. O arquivo é criptografado com o DPAPI do Windows: só o seu usuário do Windows, naquele PC, consegue lê-lo.
- **Sair** apaga esse arquivo.
- Não compartilhe o `sesion.dat`: ele dá acesso à sua conta. Não envie para lugar nenhum.
- O código é aberto para que qualquer pessoa possa revisá-lo.

## Versão beta

Esta é a versão 0.2.0. Ela adiciona a venda de cartas e skins cinzas, a transformação em gemas e o novo modo de cartas com todos os jogos ao mesmo tempo. Ainda não foi testada a fundo com muitas contas, então pode ter erros. Se você testar e encontrar um problema, conte em [Issues](https://github.com/GRobkin/Steam-Iddle-Manager/issues).

## Aviso legal

Projeto não oficial. Não tem relação com a Valve nem com a Steam. Use por sua conta e risco.

## Compilar a partir do código

Você precisa do [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0). Na raiz do repositório:

```bat
dotnet publish src\SteamIdle.App\SteamIdle.App.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o dist
```

O executável fica na pasta `dist`.

## Estrutura do projeto

| Pasta | Conteúdo |
|---|---|
| `src/SteamIdle.Core` | Motor sem interface: conexão com a Steam, login, idle, cartas, privacidade e Mercado (preços, venda e gemas). Pensado para rodar mais adiante sem janela, em um servidor. |
| `src/SteamIdle.App` | Interface gráfica em WPF. Usa o motor de `SteamIdle.Core`. |

Dependências principais: [SteamKit2](https://github.com/SteamRE/SteamKit) (conexão com a Steam) e [QRCoder](https://github.com/codebude/QRCoder) (geração do código QR).

## Próximos passos

- Modo console, para rodar sem janela em um servidor.
- Opção para iniciar junto com o Windows.

## Licença

[MIT](LICENSE): você pode usar, copiar, modificar e compartilhar o código, inclusive em outros projetos, desde que mantenha o aviso de copyright e a licença.

O `.exe` inclui bibliotecas de terceiros com suas próprias licenças, entre elas a SteamKit2 (LGPL-2.1). Os detalhes estão em [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
