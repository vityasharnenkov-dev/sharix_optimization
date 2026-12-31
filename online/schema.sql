-- Sharix Optimization: rating. Run once in Supabase, SQL Editor.

create table public.results (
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
create index results_rating on public.results (game, low_fps desc);
create index results_user on public.results (user_id, created_at desc);

-- The nickname comes from the Discord account, not from the program, so nobody can pose as someone else.
create function public.results_before_insert() returns trigger
language plpgsql security definer set search_path = '' as $$
begin
  if auth.uid() is null then raise exception 'sign in first'; end if;
  new.user_id := auth.uid();
  new.created_at := now();
  select left(coalesce(
           nullif(u.raw_user_meta_data -> 'custom_claims' ->> 'global_name', ''),
           nullif(u.raw_user_meta_data ->> 'full_name', ''),
           nullif(u.raw_user_meta_data ->> 'name', ''), 'Player'), 32)
    into new.nick from auth.users u where u.id = new.user_id;
  if (select count(*) from public.results r where r.user_id = new.user_id and r.created_at > now() - interval '1 day') >= 20 then
    raise exception 'daily limit reached';
  end if;
  return new;
end $$;
revoke all on function public.results_before_insert() from public, anon, authenticated;
create trigger results_before_insert before insert on public.results
  for each row execute function public.results_before_insert();

-- Everyone reads; a signed-in player adds and deletes only their own rows; nobody edits.
alter table public.results enable row level security;
create policy "read"       on public.results for select to anon, authenticated using (true);
create policy "add own"    on public.results for insert to authenticated with check (user_id = (select auth.uid()));
create policy "delete own" on public.results for delete to authenticated using (user_id = (select auth.uid()));
revoke all on public.results from anon, authenticated;
grant select on public.results to anon, authenticated;
grant insert (game, avg_fps, low_fps, cpu, gpu, ram, resolution) on public.results to authenticated;
grant delete on public.results to authenticated;

-- Best result of every player in every game and resolution.
create view public.leaderboard with (security_invoker = true) as
  select distinct on (user_id, game, resolution)
         id, user_id, nick, game, avg_fps, low_fps, cpu, gpu, ram, resolution, created_at
  from public.results
  order by user_id, game, resolution, low_fps desc, avg_fps desc;
revoke all on public.leaderboard from anon, authenticated;
grant select on public.leaderboard to anon, authenticated;
