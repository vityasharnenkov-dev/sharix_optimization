-- Sharix Optimization: rating. Run in Supabase, SQL Editor. Safe to run again: results and nicknames stay.

create table if not exists public.results (
  id          bigint generated always as identity primary key,
  user_id     uuid not null default auth.uid() references auth.users (id) on delete cascade,
  nick        text not null default '',
  game        text not null check (char_length(game) between 1 and 40),
  avg_fps     numeric(6,1) not null check (avg_fps between 10 and 2000),
  low_fps     numeric(6,1) not null check (low_fps between 5 and 2000),
  cpu         text not null default '' check (char_length(cpu) <= 80),
  gpu         text not null default '' check (char_length(gpu) <= 80),
  ram         text not null default '' check (char_length(ram) <= 80),
  resolution  text not null default '' check (char_length(resolution) <= 20),
  created_at  timestamptz not null default now(),
  check (low_fps <= avg_fps)
);
create index if not exists results_rating on public.results (game, low_fps desc);
create index if not exists results_user on public.results (user_id, created_at desc);

-- Players choose a public nickname. The name and the e-mail of the Google account never leave auth.users.
create table if not exists public.players (
  user_id     uuid primary key references auth.users (id) on delete cascade,
  nick        text not null check (char_length(nick) between 2 and 20)
);
create unique index if not exists players_nick on public.players (lower(nick));

create or replace function public.set_nick(new_nick text) returns void
language plpgsql security definer set search_path = '' as $$
declare n text := btrim(regexp_replace(new_nick, '\s+', ' ', 'g'));
begin
  if auth.uid() is null then raise exception 'sign in first'; end if;
  if n is null or char_length(n) not between 2 and 20 or n ~ '[[:cntrl:]<>@]' then raise exception 'bad nick'; end if;
  insert into public.players (user_id, nick) values (auth.uid(), n)
    on conflict (user_id) do update set nick = excluded.nick;
exception when unique_violation then raise exception 'nick taken';
end $$;
revoke all on function public.set_nick(text) from public, anon, authenticated;
grant execute on function public.set_nick(text) to authenticated;

-- The nickname is taken from the players table, not from the program, so nobody can pose as someone else.
create or replace function public.results_before_insert() returns trigger
language plpgsql security definer set search_path = '' as $$
begin
  if auth.uid() is null then raise exception 'sign in first'; end if;
  new.user_id := auth.uid();
  new.created_at := now();
  select p.nick into new.nick from public.players p where p.user_id = new.user_id;
  if new.nick is null then raise exception 'choose a nick first'; end if;
  if (select count(*) from public.results r where r.user_id = new.user_id and r.created_at > now() - interval '1 day') >= 20 then
    raise exception 'daily limit reached';
  end if;
  return new;
end $$;
revoke all on function public.results_before_insert() from public, anon, authenticated;
create or replace trigger results_before_insert before insert on public.results
  for each row execute function public.results_before_insert();

-- Everyone reads; a signed-in player adds and deletes only their own rows; nobody edits.
alter table public.results enable row level security;
drop policy if exists "read" on public.results; drop policy if exists "add own" on public.results; drop policy if exists "delete own" on public.results;
create policy "read"       on public.results for select to anon, authenticated using (true);
create policy "add own"    on public.results for insert to authenticated with check (user_id = (select auth.uid()));
create policy "delete own" on public.results for delete to authenticated using (user_id = (select auth.uid()));
revoke all on public.results from anon, authenticated;
grant select on public.results to anon, authenticated;
grant insert (game, avg_fps, low_fps, cpu, gpu, ram, resolution) on public.results to authenticated;
grant delete on public.results to authenticated;

alter table public.players enable row level security;
drop policy if exists "read nick" on public.players; drop policy if exists "delete own nick" on public.players;
create policy "read nick"       on public.players for select to anon, authenticated using (true);
create policy "delete own nick" on public.players for delete to authenticated using (user_id = (select auth.uid()));
revoke all on public.players from anon, authenticated;
grant select on public.players to anon, authenticated;
grant delete on public.players to authenticated;

-- Best result of every player in every game and resolution.
drop view if exists public.leaderboard;
create view public.leaderboard with (security_invoker = true) as
  select distinct on (r.user_id, r.game, r.resolution)
         r.id, r.user_id, coalesce(p.nick, r.nick) as nick, r.game, r.avg_fps, r.low_fps, r.cpu, r.gpu, r.ram, r.resolution, r.created_at
  from public.results r left join public.players p on p.user_id = r.user_id
  order by r.user_id, r.game, r.resolution, r.low_fps desc, r.avg_fps desc;
revoke all on public.leaderboard from anon, authenticated;
grant select on public.leaderboard to anon, authenticated;
