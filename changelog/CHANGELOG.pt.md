# Changelog

Novidades de cada versão do Glide para Windows. O Glide mostra as novas entradas uma vez após se atualizar, e as notas de cada versão no GitHub vêm daqui, então escreva para quem usa o Glide. Adicione uma entrada para cada mudança que vale a pena conhecer na próxima versão antes de criar a tag. Esta é uma tradução de CHANGELOG.md, que é o original.

## 0.15.0 — 2026-12-21

### Novidades

- **A barra pode ficar na barra de tarefas.** Mude Configurações › Barra superior › Posição para Na barra de tarefas, e seus espaços de trabalho e números usam o espaço livre da barra de tarefas: à esquerda dos ícones quando estão centralizados, ou entre eles e a bandeja quando estão à esquerda. As janelas ganham o lugar que a barra ocupava, a barra de tarefas continua como está e, se faltar espaço, o menos importante sai do caminho.

## 0.14.0 — 2026-12-10

### Novidades

- **O Bluetooth mostra todos os dispositivos conectados,** em vez de "2 dispositivos": um ícone do que é cada um (fones de ouvido, um mouse, um teclado…), ou o nome dele se preferir (Configurações › Barra superior › Mostrar dispositivos como), cada um com a bateria. Só o dispositivo com pouca bateria fica âmbar ou vermelho. Passe o mouse para ver qual ícone é qual.
- **Reorganize a barra superior arrastando.** Arraste o cartão de um item em Configurações › Barra superior sobre outro para ocupar o lugar dele, ou segure Ctrl e arraste o item na própria barra.

## 0.13.0 — 2026-12-10

### Novidades

- **Mais três itens para a barra superior.** Escolha-os em Configurações › Barra superior.
- **Microfone e câmera em uso:** um ícone âmbar enquanto algum app os usa; ao passar o mouse, mostra qual. Clique para abrir as configurações de privacidade do Windows.
- **Bluetooth:** os dispositivos conectados, com a bateria quando eles informam, em âmbar quando algum está com pouca carga. Passe o mouse para ver a bateria de cada um.
- **Próximo evento:** a reunião em andamento ou a próxima, com quanto falta para começar, dos calendários das contas adicionadas ao Windows e dos links de calendário que você colar nas configurações (os endereços iCal do Google Agenda e do Outlook). Clique para entrar em uma reunião online.
- **O cartão do relógio mostra o mês,** com o dia de hoje marcado, e os eventos de hoje e de amanhã.

## 0.12.2 — 2026-12-03

### Mudanças

- **Com a barra superior, a exibição dos espaços de trabalho não aparece mais.** Trocar de espaço de trabalho ou de layout, ou enviar uma janela para outro lugar, mostrava os espaços perto da parte inferior da tela, repetindo o que a barra já mostra. Monitores sem a barra continuam mostrando, assim como o aviso quando um app não pode ficar mais estreito.

## 0.12.1 — 2026-12-03

### Mudanças

- **Uma barra superior mais limpa.** A linha clara em volta sumiu, os cantos dos destaques acompanham os da barra e os itens ficam mais próximos. O layout aparece como um ícone, os limites do Claude como duas barrinhas, a velocidade da rede ocupa menos espaço e o app em primeiro plano aparece com o nome que o Windows mostra para ele ("Terminal", não "Windows Terminal Host").
- **No layout em mosaico, o mapa da barra mostra suas janelas** como estão dispostas na tela, com a que está em foco destacada, em vez de uma fileira de colunas.
- **Os cartões de CPU e memória mostram os apps que mais usam, com barras,** como o do Claude.

## 0.12.0 — 2026-12-03

### Novidades

- **Uma barra em cada monitor.** Ative-a em Configurações › Barra superior ou com Win+Ctrl+B. Ela mostra seus espaços de trabalho (clique em um para alternar), um mapa das colunas, os ícones das janelas, o layout e o app em primeiro plano, e o que você escolher entre: o que está tocando, seu uso do Claude, CPU, memória, GPU, disco, rede, volume, bateria e o relógio. Passe o mouse sobre um número para ver mais, como os apps que mais usam CPU ou memória, e clique para abrir o Gerenciador de Tarefas, as Configurações ou o calendário. Escolha os itens e a ordem deles, a posição, o tamanho e as cores da barra, quais monitores têm uma e se ela é translúcida. As janelas ficam ao lado dela, e ela sai da frente de apps em tela cheia.
- **Os limites do seu plano do Claude na barra.** Quando o Claude Code está conectado no seu PC, a barra mostra quanto você usou dos limites de 5 horas e semanal, e ao passar o mouse mostra quando cada um renova, além dos tokens, sessões e modelos de hoje. O Glide envia o login do Claude Code só para a Anthropic e nunca o renova, e os registros do Claude Code nunca saem do seu PC. Ele lê o mesmo uso que o /usage do Claude Code mostra, que a Anthropic pode mudar.
- **Redefina o Glide sem fechá-lo.** Win+Ctrl+Shift+Backspace, ou Redefinir o Glide no menu da bandeja, coloca cada janela de volta no lugar e reinicia os atalhos, para quando algo dá errado.
- **Pesquise nas configurações.** A caixa de pesquisa encontra qualquer configuração em qualquer página.

### Correções

- **Conectar ou desconectar um monitor coloca as janelas de volta no lugar.** O Glide organizava as janelas uma só vez, enquanto o Windows ainda as movia, e algumas ficavam no lugar errado até reiniciar o Glide. Agora ele as organiza de novo quando o Windows termina, inclusive ao acordar.

## 0.11.1 — 2026-10-20

### Mudanças

- **No layout em mosaico: em tela cheia, as setas percorrem as janelas em ordem.** Win+seta para a direita e Win+seta para cima vão para a próxima janela, Win+seta para a esquerda e Win+seta para baixo para a anterior, voltando ao início ao chegar ao fim, então você não precisa lembrar onde cada janela fica por baixo. As abas de um grupo vêm uma por uma, e com Shift as setas movem a janela focada uma posição.

## 0.11.0 — 2026-10-20

### Novidades

- **No layout em mosaico, Win+Ctrl+F deixa todo o espaço de trabalho em tela cheia.** Cada janela preenche a tela, com a focada por cima, até você pressionar Win+Ctrl+F de novo. Win+setas passam de uma janela para outra sem sair da tela cheia, e janelas novas também abrem em tela cheia.

## 0.10.2 — 2026-10-19

### Correções

- **No layout em mosaico, Win+seta para cima e Win+seta para baixo primeiro trocam de aba dentro de um grupo de abas e só depois passam para o mosaico naquela direção.** Quando não restam mais abas naquela direção, elas passam para o mosaico que está nela.
- **No layout em mosaico, os mosaicos ao lado de um app com largura mínima encolhem para caber nele, em vez de se sobreporem.** O Glide aprende a largura mínima de cada app e, quando um redimensionamento para nessa largura, uma mensagem explica por quê.

## 0.10.1 — 2026-10-19

### Correções

- **No layout em mosaico, Win+[ e Win+] criam grupos de abas.** Win+[ adiciona a janela em foco a um grupo de abas, uma coluna de abas, e Win+] tira uma aba para o próprio mosaico, como já faziam na rolagem. Arrastar uma janela para uma barra de abas funciona como antes.

## 0.10.0 — 2026-10-19

### Novidades

- **Mosaico agora é um layout em espiral.** Win+Ctrl+T muda um espaço de trabalho para um layout em que todas as janelas cabem na tela: uma janela a preenche, duas a dividem em metades, e a partir da terceira a última coluna se divide de novo, alternando em cima e embaixo com esquerda e direita. Ele usa 2 colunas, ou 3 com o novo Win+Ctrl+G, que também é o que o Glide escolhe em monitores ultrawide. Voltar para Rolagem mantém suas janelas na mesma ordem.
- **Mova-se por um espaço de trabalho em mosaico pela direção.** Win+setas focam o bloco ao lado do focado, e Win+Shift+setas o trocam de lugar com esse vizinho. Percorrer as larguras (Win+Ctrl+R) muda como o bloco focado divide o espaço com os blocos seguintes, e Win+Ctrl+F amplia um bloco para preencher a tela até você pressionar de novo.
- **Escolha quantas colunas os espaços de trabalho em mosaico usam** em Configurações › Geral › Colunas do mosaico: Automático (3 em monitores ultrawide, senão 2), 2 ou 3.

### Mudanças

- **Enviar uma janela a outro espaço de trabalho move só essa janela.** Win+Shift+1…9 e Win+Ctrl+Shift+←/→ levavam a coluna inteira; agora só a janela focada vai, como uma coluna própria, e você continua no espaço de trabalho em que está.

### Correções

- **Português do Brasil na configuração Layout.** A descrição dela em Configurações › Geral agora está em português do Brasil (“tela”, “você”) em vez de europeu.

## 0.9.3 — 2026-10-19

### Novidades

- **Layout em mosaico.** Win+Ctrl+T alterna o espaço de trabalho atual entre a faixa com rolagem e um layout em mosaico, em que todas as colunas dividem a tela e cabem juntas, sem rolagem. Cada espaço de trabalho mantém o próprio layout, mesmo depois de reiniciar o Glide. Percorrer as larguras de uma coluna (Win+Ctrl+R) dá a ela uma parte maior ou menor, arrastar a borda a redimensiona, e Win+Ctrl+F continua deixando a coluna com largura total até você pressionar de novo.
- **Escolha o layout com que os novos espaços de trabalho começam** em Configurações › Geral › Layout: Rolagem, como antes, ou Mosaico. Os espaços de trabalho que você alternou com Win+Ctrl+T mantêm o seu.

## 0.9.2 — 2026-10-16

### Novidades

- **Novidades também fala o seu idioma.** As notas que o Glide mostra após uma atualização, e em Novidades, agora estão no mesmo idioma do resto do Glide.

## 0.9.1 — 2026-10-16

### Novidades

- **O Glide fala o seu idioma.** O Glide agora está disponível em francês, alemão, japonês, chinês simplificado, coreano e português do Brasil, além de inglês e espanhol, inclusive o instalador. Ele segue o idioma de exibição do Windows, ou você escolhe um em Configurações › Geral › Idioma.

## 0.9.0 — 2026-10-15

### Novidades

- **Veja onde a janela arrastada vai ficar.** Enquanto você arrasta uma janela, um contorno na cor do contorno de foco mostra a coluna em que ela entraria, incluindo a barra de abas. Sobre outro monitor, uma barra mostra onde ela ficaria entre as colunas desse monitor. Sem destaque, ela volta para o lugar de origem.
- **Um menu da bandeja mais completo.** Ele lista os espaços de trabalho em uso com o número de janelas de cada um; escolha um para ir até lá. Em **Atalhos** está cada ação com o seu atalho, para executá-la pelo menu. Quando “Assumir os atalhos do Windows” está desativado, o menu também lista os atalhos que o Windows mantém.
- **Todos os atalhos em uma página.** Win+Ctrl+/ (a tecla com ? em um teclado americano) mostra todos; pressione de novo ou Esc para fechar. Ele também fica no menu da bandeja, em Atalhos.
- **Relatar um problema**, no menu da bandeja e em Configurações › Geral. O Glide reúne o registro e as configurações em um zip, sem os títulos das janelas, e abre um novo issue no GitHub para você descrever o que aconteceu e anexar o zip. Nada é enviado automaticamente.
- **O Glide fala espanhol.** Quando o Windows está em espanhol, o Glide também está, inclusive o instalador. Novidades continua em inglês.

### Correções

- **Tela cheia continua em tela cheia.** Um vídeo, um jogo ou F11 em um navegador não é mais puxado de volta para a sua coluna. O Glide o deixa em paz, oculta o contorno de foco, o escurecimento e a barra de abas sobre ele, e deixa a roda horizontal e os gestos do touchpad chegarem até ele.
- Alternar para outra área de trabalho virtual do Windows e voltar mantém as suas colunas na mesma ordem.
- Fechar uma janela não tira mais o foco das janelas do próprio Glide, como Novidades ou Configurações.

## 0.8.1 — 2026-10-14

### Correções

- Clicar em **Continuar** na janela Novidades fechava o Glide. Agora, fechar uma janela mantém o Glide em execução.
- O ícone da bandeja mostra todos os espaços de trabalho em uso: uma grade 3×3 com os nove espaços de trabalho, os em uso acesos e o ativo mais brilhante. Com apenas um em uso, ele mostra o número como antes.

## 0.8.0 — 2026-10-14

### Novidades

- **Escurecer as janelas sem foco.** As janelas atrás da que está em foco no mesmo monitor ficam mais escuras, para que a janela em foco se destaque. Desativado por padrão; ative e defina o quanto escurecer em Configurações › Aparência.
- **Todos os espaços de trabalho em uso são listados.** A dica do ícone da bandeja e o menu mostram todos os espaços de trabalho que têm janelas. O ícone continua mostrando o ativo.
- **Os números dos espaços de trabalho na tela ao alternar** podem ser desativados em Configurações › Aparência.
- **Instalar atualizações automaticamente.** Desativado por padrão. Ative em Configurações › Atualizações, e o Glide instala uma nova versão assim que a encontra e depois reinicia.

### Mudanças

- As versões ainda não têm assinatura de código, então o Windows SmartScreen pode avisar na primeira vez que você executar o Glide: escolha **Mais informações › Executar assim mesmo**.
- A política de privacidade do instalador não tem mais um link para uma política de assinatura de código.

## 0.7.0 — 2026-10-14

### Novidades

- **O Glide se mantém atualizado.** Duas vezes por dia ele busca uma nova versão e a oferece pelo ícone da bandeja. Todo download é verificado antes de ser instalado, e o Glide devolve as suas janelas ao lugar, atualiza e reinicia. Desative em Configurações › Atualizações, ou durante a instalação.
- **Novidades.** Após uma atualização, o Glide mostra o que mudou, como aqui. Encontre-o de novo no menu da bandeja.
- **Os apps voltam para onde você os deixa.** O Glide lembra o monitor, o espaço de trabalho, a largura da coluna e a posição de cada app na faixa. A janela de um app reaberto abre ali, e após uma reinicialização as suas janelas abertas são organizadas do mesmo jeito. Desative ou esqueça tudo em Configurações › Geral.
- **O Glide é de código aberto**, sob a licença MIT: [github.com/QuackByte/glide-windows](https://github.com/QuackByte/glide-windows).

### Mudanças

- O instalador mostra a política de privacidade do Glide e deixa você escolher se o Glide busca atualizações.

## 0.6.0 — 2026-10-14

### Novidades

- **Ícones de apps** ao lado dos títulos das janelas na visão geral e nas barras de abas.
- **A visão geral rola** quando uma faixa é longa demais para a tela, em vez de encolher os blocos até ficarem ilegíveis. A roda rola a linha sob o ponteiro.

### Correções

- As barras de abas deslizam com a sua coluna em vez de saltar à frente dela.
- Depois de empilhar ou desempilhar, o contorno de foco podia aparecer onde a janela estava antes. Agora ele acompanha a janela.

## 0.5.0 — 2026-10-14

### Novidades

- **Vários monitores**: cada monitor tem a sua própria faixa e nove espaços de trabalho. Win+Alt+←/→ movem o foco entre monitores; Win+Alt+Shift+←/→ enviam a coluna em foco para o outro.
- **Arrastar e soltar**: solte uma janela em uma barra de abas para adicioná-la às abas, sobre outra janela para empilhá-la ali, ou em outro monitor para movê-la.
- **Um contorno de foco para todos os apps**, inclusive os apps Electron, com uma espessura que você pode definir.
- **Gestos de três dedos no touchpad** deslizam pela faixa.
- “Abrir o Glide ao entrar” no menu da bandeja.

## 0.4.1 — 2026-10-14

A primeira versão do Glide para Windows.
