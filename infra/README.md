# Инфраструктура: сайт в Azure

`main.bicep` описывает всё, что нужно сайту, в одной группе ресурсов:

| Ресурс | Зачем | Цена |
|---|---|---|
| Container App `juzmowie` (Consumption, 0–1 реплика) | приложение из образа GHCR, режим `Claude:Mode=Offline` | в пределах ежемесячного бесплатного объёма Container Apps |
| PostgreSQL Flexible Server, Burstable B1ms, 32 GB | разборы ответов и очередь (`answer_reviews`) | бесплатно по 12-месячной программе (750 ч/мес, 32 GB); без неё ≈ $13–16/мес |
| Log Analytics | логи контейнера, лимит 0,15 GB/день | первые гигабайты в месяц бесплатны |
| Managed identity `juzmowie-app` | вход приложения в Postgres (Entra, без паролей) | бесплатно |
| Managed identity `juzmowie-deploy` | деплой из GitHub Actions по OIDC, роль Contributor на группу | бесплатно |

Паролей и секретов нет: приложение получает токен Entra своей identity, CI входит в Azure по OIDC-токену GitHub (доверие — только окружению `production` этого репозитория). Postgres открыт только для сервисов Azure, вход — только через Entra.

Простой контейнера сворачивается до нуля реплик: первый запрос после паузы ждёт запуска (несколько секунд).

## Первое развёртывание

Нужны Azure CLI (`winget install Microsoft.AzureCLI`) и GitHub CLI (`winget install GitHub.cli`), вход в оба: `az login`, `gh auth login`.

```powershell
# 1. Группа ресурсов и всё остальное (регион — Poland Central)
az group create --name juzmowie --location polandcentral
az deployment group create --resource-group juzmowie --template-file infra/main.bicep --query properties.outputs

# 2. Переменные для деплоя из CI (не секреты: это идентификаторы) и окружение production
gh api --method PUT repos/JustDimcore/PolishLearningPortal/environments/production
gh variable set AZURE_CLIENT_ID --body "<deployClientId из вывода>"
gh variable set AZURE_TENANT_ID --body "<tenantId>"
gh variable set AZURE_SUBSCRIPTION_ID --body "<subscriptionId>"
gh variable set AZURE_RESOURCE_GROUP --body juzmowie
gh variable set AZURE_CONTAINER_APP --body juzmowie
```

Дальше каждый push в `main` собирает образ и job `deploy` переключает приложение на него (`az containerapp update --image ...:sha-<коммит>`), затем проверяет `/health/ready`.

## Вход через Google и Microsoft

Вход — OpenID Connect с `id_token` через `form_post`: сайту нужны только client ID, секретов нет. Пока параметры `googleClientId` и `microsoftClientId` в `main.bicep` пустые, провайдер выключен; если пусты оба, кнопки «Войти» на сайте нет. Адрес сайта ниже — `<host>` (вывод `url` развёртывания).

Локально настоящие провайдеры не работают (для `form_post` браузер требует HTTPS) — для разработки есть вход `dev`: `dotnet run --project src/Api -- --Auth:DevLogin=true`.

**Microsoft** (личные и рабочие аккаунты):

```powershell
az ad app create --display-name "JużMówię" --sign-in-audience AzureADandPersonalMicrosoftAccount --web-redirect-uris https://<host>/api/account/callback/microsoft --enable-id-token-issuance true --query appId -o tsv
az ad app update --id <appId> --set api.requestedAccessTokenVersion=2
```

**Google**: [Google Cloud Console](https://console.cloud.google.com/) → новый проект → APIs & Services → OAuth consent screen (External; название, email поддержки; scopes `openid`, `profile`; опубликовать) → Credentials → Create credentials → OAuth client ID → Web application, Authorized redirect URI `https://<host>/api/account/callback/google`. Нужен только Client ID; Client secret не используется.

Затем впишите оба ID значениями по умолчанию параметров в `main.bicep` (это не секреты — так их не потеряет следующий `az deployment group create`) и разверните заново.

## Вход по логину и паролю

Выключен по умолчанию. Включить: значение параметра `passwordSignIn` в `main.bicep` поменять на `true` и заново развернуть шаблон. Отдельной регистрации и секретов не нужно.

## Изменения инфраструктуры

Правка `main.bicep` → снова `az deployment group create ...` (команда идемпотентна). Учтите: образ при этом вернётся к параметру `image` (`:latest`, тот же последний `main`), следующий push снова поставит образ коммита.

## Посмотреть, что происходит

```powershell
az containerapp logs show --name juzmowie --resource-group juzmowie --follow
az containerapp revision list --name juzmowie --resource-group juzmowie --output table
```

Доступ к базе с локальной машины по умолчанию закрыт (правило файрвола — только сервисы Azure, администратор Entra — только identity приложения). Для отладки: временное правило на свой IP и себя администратором Entra в портале (Postgres → Authentication), потом убрать.

## Страховка от списаний (guard.bicep)

Бюджет на группу `juzmowie` ($1 в месяц). Когда фактические расходы за месяц его превышают, группа действий шлёт письмо и запускает Logic App, которая удаляет группу `juzmowie` целиком. Так после конца бесплатных 12 месяцев (1 января 2028) или при случайном выходе за лимиты сайт просто исчезает, а не начинает стоить денег. Данные базы при этом теряются.

Сама страховка лежит в отдельной группе `juzmowie-guard`, чтобы не удалить саму себя. Учёт расходов в Azure запаздывает на 8–24 часа, поэтому до срабатывания может набежать немного больше бюджета.

```powershell
az group create --name juzmowie-guard --location polandcentral
az deployment group create --resource-group juzmowie-guard --template-file infra/guard.bicep --parameters alertEmail=<ваш email>
```

Где посмотреть и как отключить, если решите платить за сайт:
- портал → Cost Management → Budgets, область — группа `juzmowie`: бюджет `juzmowie-guard`, текущие расходы, порог; удалить бюджет или поднять сумму;
- целиком: `az group delete --name juzmowie-guard` (бюджет в группе сайта удалите там же, в Budgets).

Log Analytics бесплатен до 5 GB в месяц на аккаунт, поэтому дневной лимит в `main.bicep` — 0,15 GB: за месяц больше 5 GB не наберётся, и платные логи не сработают как превышение бюджета.

## Удалить всё

```powershell
az group delete --name juzmowie
```
