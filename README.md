# PrintFlow HD

Aplicativo Windows 11 para usar uma impressora térmica USB (como a Bematech MP-4200 TH) em computadores clientes via TCP RAW. Não usa compartilhamento de impressoras do Windows.

## Instalar

Acesse [Releases](https://github.com/tiago9643-lab/PrintFlow-HD/releases), baixe o instalador da versão mais recente e execute. Não há download de drivers automático. O instalador ainda não possui assinatura digital. Antes da primeira instalação, saia completamente da versão anterior pelo ícone da bandeja.

No servidor, escolha a fila física USB, o IP e porta (normalmente 9100) e libere o firewall executando **o PrintFlow HD** como administrador. A regra se restringe à rede local privada/domínio. Inicie o servidor. Reative a inicialização automática em Configurações (somente na primeira migração de versão portátil). A fila cliente existente continua funcionando se IP e porta não mudarem.

## Inicialização automática do servidor (0.6.3)

No computador da impressora física, selecione a fila USB e o IP local e clique Iniciar servidor. Confirme que é a máquina USB. O PrintFlow salva o papel de servidor e registra a inicialização automática para este usuário do Windows. Em Configurações, a opção única Ligar o servidor automaticamente permite habilitar/desabilitar; para ativar, salve. O servidor configurado inicia também quando o aplicativo é aberto normalmente, e aguarda indefinidamente a rede e o spooler disponibilizarem o mesmo IP/fila salvos. Parar servidor cancela essa espera sem apagar sua configuração.

Nos clientes, não marque a opção e não clique Iniciar servidor. A fila TCP/IP do Windows continua funcionando mesmo com o PrintFlow fechado. A opção de inicialização antiga que somente abria o aplicativo sem ativar o servidor deixa de iniciar o aplicativo, a menos que você habilite o assistente inteligente na aba Inteligente. O aplicativo inicia após o usuário entrar no Windows, não antes do login: a impressão por rede requer que o computador servidor esteja ligado, sem suspensão e com essa sessão ativa. Se o Windows desabilitou o item de inicialização, confira Configurações > Aplicativos > Inicialização no servidor.

## Impressão inteligente no Chrome (0.6.7, experimental)

No computador onde o Chrome imprime, abra a aba Inteligente (terceira aba, entre Cliente de Rede e Diagnóstico). A versão 0.6.6 corrige o problema que impedia a aba de aparecer. Selecione a fila A4 (Epson L3150) e a fila térmica usada no sistema (por exemplo, PrintFlow HD - Bematech no cliente). Marque Ativar assistente e, para funcionar sem abrir o aplicativo manualmente, Iniciar somente o assistente com o Windows. Salve. O programa fica na bandeja, e esta opção não inicia o servidor USB no cliente.

Escolha cada uma das duas impressoras manualmente no Chrome pelo menos uma vez, para que apareçam como destinos recentes. Abra o Pix, cupom ou DANFE normalmente. O assistente tenta escolher a fila na prévia de impressão. Para PDFs DANFE de Focus NFe, lê em memória apenas o modelo fiscal na chave da URL: 55 para A4, 65 para térmica. Não registra nem envia a URL, chave ou conteúdo. Para outros documentos, usa palavras inteiras no título da aba do navegador. As regras são editáveis. Títulos genéricos ou ambíguos não alteram a seleção. Ctrl+Alt+F9 seleciona A4 e Ctrl+Alt+F10 seleciona a térmica quando a prévia estiver aberta. A seleção não altera a impressora padrão do Windows e não clica em Imprimir. Confira o destino antes de confirmar. Desde 0.6.7, o assistente tenta selecionar uma única vez por prévia e aguarda a conclusão da troca. Quando o Chrome expõe um item de destino visível e verificável, o assistente pode realizar um clique nele e restaurar o cursor; caso contrário, usa a automação acessível. Nunca clica no botão Imprimir. Se o Chrome não confirmar a troca, não fica repetindo. Feche a prévia, aguarde alguns segundos e abra outra, ou use o atalho.

Se a seleção não funcionar, use Diagnosticar prévia (30 s) e abra a prévia no Chrome; o tipo fiscal reconhecido, número de controles de destino e destino ficam somente na tela local. Não compartilhe informações pessoais. O assistente depende dos controles acessíveis da versão do Chrome instalada; pode não funcionar se o sistema usa impressão direta sem prévia ou o título não identifica o documento. A qualidade continua sendo determinada pelo driver e preferências de impressão do Chrome.

## Atualizações

A aba Atualizações verifica automaticamente a versão publicada a cada seis horas, oferece download do instalador e valida tamanho e SHA-256 anunciado na API oficial do GitHub. Instala mediante confirmação, apenas sem transferências ativas. Mantém o caminho da instalação e preferências no perfil do usuário. O servidor volta a iniciar após atualização quando estava ativo. Execute em modo comum para atualizar. A verificação não equivale a assinatura independente de código; confie somente no repositório oficial.

## Qualidade e restauração da janela (0.6.2)

Na aba Qualidade, selecione a fila efetivamente usada no PC cliente, escolha papel, resolução e orientação e clique em Salvar e aplicar qualidade. O PrintFlow guarda um perfil separado por fila no arquivo local de preferências e lê novamente os valores do DEVMODE do usuário no Windows para confirmar se o driver aceitou. Se for diferente, não mostra confirmação falsa; Reaplicar perfil salvo permite tentar novamente sem sobrescrever automaticamente o Windows ao iniciar. Preferências do driver abre o diálogo nativo e grava a configuração validada no Windows; opções privadas como densidade e corte continuam sob responsabilidade do driver. As preferências do Edge por documento podem prevalecer. A qualidade configurada no servidor não altera dados RAW já renderizados em outro PC.

A janela agora é ocultada/restaurada sem alternar ShowInTaskbar, com clique no ícone da bandeja, menu Abrir e reabertura pelo atalho. O servidor fica ativo enquanto a janela está oculta.

## Diagnóstico de tráfego

O monitor não derruba o servidor por repetição. A aba Tráfego reconhece fluxos completos compostos exclusivamente por consultas documentadas ESC/POS DLE EOT n, ESC/Bema ENQ e GS F8 31. Não interpreta comandos encontrados dentro de imagens ou recibos. O modo padrão apenas identifica; a separação experimental exige selecionar o modo correto e confirmação e não retorna estado físico ao cliente. Não inventa respostas online, papel ou tampa. Para identificar a requisição real, ative a captura local de 60 segundos e imprima uma vez. Hexadecimal limitado a fluxos de até 16 bytes, sem envio externo; não compartilhe dados pessoais. Comandos desconhecidos nunca são filtrados pelo tamanho. A captura registra também fragmentos curtos enquanto uma conexão aguarda resposta. Fragmentos não são tratados como consultas completas. Em conexões que não encerram TCP, a leitura pode expirar.

## Compilar

GitHub Actions compila .NET Framework/WinForms com o compilador Windows, executa testes do classificador e gera um instalador via Inno Setup. Cada nova versão precisa incrementar VersionText e as versões de assembly em Updater.cs, o título do programa é atualizado automaticamente. O fluxo publica uma release nova após a compilação e testes; não substitui versões já publicadas.

Use apenas em rede local confiável. TCP RAW não possui criptografia ou autenticação. Não exponha a porta 9100 na internet. O software não gera ou valida documentos fiscais. O spooler indica recebimento, não confirma impressão física.
