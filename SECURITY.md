# Segurança

O PS2 Kit formata discos com permissão de administrador e baixa programas da internet para gravar no pendrive. Uma
falha nessas partes é coisa séria, e queremos saber dela antes de todo mundo.

## O que conta como falha de segurança

- O programa aceitar formatar ou gravar num disco que não é pendrive, cartão ou HD externo USB, ou no disco do Windows.
- O programa formatar um disco diferente do que a pessoa escolheu e confirmou.
- Outro programa conseguir fazer o PS2 Kit formatar ou gravar sem a pessoa pedir.
- Um arquivo baixado ser gravado sem conferência, ou fora da pasta em que devia ficar.
- O programa renomear, criar ou apagar arquivo fora do pendrive e fora da pasta de jogos escolhida nas Configurações.

## Como avisar

**Não abra uma issue pública.** Use o aviso particular do GitHub: na página do repositório, aba **Security**, botão
**Report a vulnerability**. Conte a versão do programa, o Windows, o que você fez e o que aconteceu. Se tiver, junte o
texto de "Copiar detalhes" e o arquivo `dados\log\discos.log` (ele não guarda o número de série inteiro do disco).

## O que esperar

- Só a versão mais nova recebe correção.
- O projeto é mantido por uma pessoa, no tempo livre: a resposta pode levar alguns dias.
- Quem avisou é citado nas novidades da versão que corrige, se quiser.
