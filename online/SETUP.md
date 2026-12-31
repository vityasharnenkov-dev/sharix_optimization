# Як під'єднати рейтинг

Потрібно один раз, це робить власник програми.

## 1. Supabase

1. Зайди на https://supabase.com, увійди й натисни **New project**. Регіон: Frankfurt. Пароль бази збережи собі.
2. Відкрий **SQL Editor**, встав увесь файл [schema.sql](schema.sql) і натисни **Run**.
3. Відкрий **Authentication → URL Configuration → Redirect URLs** і додай:

   ```
   http://localhost:53682/callback
   ```

## 2. Google

1. Зайди на https://console.cloud.google.com, угорі вибери **New Project**. Назва: Sharix Optimization.
2. Відкрий **Google Auth Platform → Get started**: назва програми, твоя пошта, **External**, ще раз пошта, згода з правилами, **Create**.
3. **Clients → Create client → Web application**. У **Authorized redirect URIs** додай адресу, де `ПРОЄКТ` це назва з адреси твого проєкту Supabase:

   ```
   https://ПРОЄКТ.supabase.co/auth/v1/callback
   ```

4. Натисни **Create** і одразу скопіюй **Client ID** і **Client secret** або завантаж JSON: потім секрет повністю не показують.
5. **Audience → Publish app**. Без цього увійти зможуть лише додані вручну тестові користувачі.

## 3. З'єднати їх

У Supabase відкрий **Authentication → Sign In / Providers → Google**, увімкни його, встав Client ID і Client Secret та збережи.

## 4. Програма

У Supabase відкрий **Project Settings → API Keys**. Для програми потрібні лише дві речі:

- **Project URL**, наприклад `https://abcd.supabase.co`
- **Publishable key** (або старий **anon public**)

Їх записують у `src/Online.cs` у поля `Url` і `Key`, потім запускають `src/build.ps1`.

Ці два значення публічні, їх видно в кожній копії програми. Базу захищають правила зі `schema.sql`.

**Нікому не давай і не клади в програму:** Client secret від Google, ключ `service_role` або `secret` і пароль бази.

## Що варто знати

- Безкоштовний проєкт Supabase засинає після тижня без запитів. Розбудити його можна кнопкою в Supabase.
- FPS гравці вводять самі, тому результати можна підробити. Зайвий рядок видаляється в **Table Editor → results**.
- Гравці бачать нік, FPS, процесор, відеокарту, пам'ять і роздільність. Нік гравець вигадує сам. Ім'я й пошта з Google зберігаються лише в Supabase і в рейтингу не показуються.
