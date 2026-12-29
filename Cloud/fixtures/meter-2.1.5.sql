-- StudyMeter 2.1.5. No study-room data or configuration is changed.
begin;
create schema if not exists meter_private;
revoke all on schema meter_private from public, anon, authenticated;
create table if not exists meter_private.people (
  id uuid primary key references auth.users(id) on delete cascade,
  nickname text not null, sharing boolean not null default false,
  study_day text, minutes int check(minutes between 0 and 1440), studying boolean,
  seen timestamptz, token text unique, expires timestamptz,
  failures int not null default 0, window_start timestamptz not null default now()
);
-- Existing 1.2 snapshots do not reveal how much of today's total was consecutive.
alter table meter_private.people add column if not exists run_minutes int
  check (run_minutes between 1 and 1440 and run_minutes <= minutes);
-- Only the latest total is kept. Older clients have no weekly value.
alter table meter_private.people add column if not exists week_minutes int
  check (week_minutes between 0 and 10080 and week_minutes >= minutes);
-- One cumulative credit per connected profile. Only whole points are accepted.
-- A missing value means the client hasn't published a tier yet.
alter table meter_private.people add column if not exists tier_units bigint
  check (tier_units between 0 and 3600000000000 and tier_units % 360000 = 0);
-- Opt-in per latest published snapshot. Old senders keep the three-minute lease.
alter table meter_private.people add column if not exists sparse boolean;
create table if not exists meter_private.pairs (
  a uuid references meter_private.people(id) on delete cascade,
  b uuid references meter_private.people(id) on delete cascade,
  primary key(a,b), check(a<b)
);
create index if not exists meter_pairs_b on meter_private.pairs(b);
alter table meter_private.people enable row level security;
alter table meter_private.pairs enable row level security;
revoke all on meter_private.people, meter_private.pairs from public, anon, authenticated;

create or replace function public.meter_action(op text, args jsonb default '{}'::jsonb)
returns jsonb language plpgsql security definer set search_path='' as $meter$
declare
  me uuid := auth.uid();
  peer uuid;
  requested uuid;
  notice jsonb := '{}'::jsonb;
  nick text := btrim(args->>'name');
  study_time timestamp := (now() at time zone 'Asia/Seoul') - interval '5 hours';
  today text := to_char(study_time,'YYYY-MM-DD');
  monday text := to_char(date_trunc('week',study_time),'YYYY-MM-DD');
  sent_day text := args->>'day';
  person meter_private.people%rowtype;
  active_run int;
  week_total int;
  tier_credit bigint;
  send_changes boolean := false;
  result jsonb;
begin
  if me is null then raise exception 'Unauthorized'; end if;
  if op='read' and args ? 'peer' then
    if jsonb_typeof(args->'peer') is distinct from 'string'
       or args->>'peer' !~* '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
      then return '{"error":"invalid"}'::jsonb; end if;
    requested := (args->>'peer')::uuid;
  end if;
  if op in ('invite','join','rename') then
    if coalesce(length(nick),0) not between 1 and 20 or nick ~ '[[:cntrl:]]' then
      return '{"error":"name"}'::jsonb;
    end if;
    insert into meter_private.people(id,nickname) values(me,nick) on conflict(id) do nothing;
  end if;
  select * into person from meter_private.people where id=me for update;
  if not found then
    return '{"name":"","sharing":false,"members":[]}'::jsonb ||
      case when requested is null then '{}'::jsonb else jsonb_build_object('partial',requested) end;
  end if;

  case op
  when 'invite' then
    update meter_private.people set token=upper(substr(replace(gen_random_uuid()::text,'-',''),1,8)),
      expires=now()+interval '10 minutes' where id=me;
  when 'join' then
    if person.window_start <= now()-interval '10 minutes' then
      update meter_private.people set failures=0,window_start=now() where id=me;
    elsif person.failures>=8 then return '{"error":"rate"}'::jsonb;
    end if;
    update meter_private.people set token=null,expires=null
      where token=upper(args->>'code') and expires>now() and id<>me returning id into peer;
    if not found then
      update meter_private.people set failures=failures+1 where id=me;
      return '{"error":"code"}'::jsonb;
    end if;
    insert into meter_private.pairs values(least(me,peer),greatest(me,peer)) on conflict do nothing;
    update meter_private.people set failures=0 where id=me;
    perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
  when 'rename' then null;
  when 'revoke' then
    update meter_private.people set token=null,expires=null where id=me;
  when 'remove' then
    delete from meter_private.pairs where (a=me and b::text=args->>'id') or (b=me and a::text=args->>'id')
      returning case when a=me then b else a end into peer;
    if found then
      update meter_private.people set token=null,expires=null where id=me;
      perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
    end if;
  when 'hide' then
    update meter_private.people set sharing=false,sparse=null,minutes=null,run_minutes=null,week_minutes=null,tier_units=null,
      study_day=null,studying=null,seen=null where id=me;
    send_changes := person.sharing;
  when 'share', 'update' then
    if op='update' and not person.sharing then return '{"error":"disabled"}'::jsonb; end if;
    -- Clients without weekly totals previously rolled over at 04:00. Their
    -- day differs only until 05:00. Keep the submitted date on that snapshot.
    if sent_day is distinct from today and
      (args ? 'weekMinutes' or args ? 'tierUnits' or sent_day is distinct from to_char(study_time + interval '1 hour','YYYY-MM-DD'))
      then return '{"error":"invalid"}'::jsonb; end if;
    if coalesce(args->>'minutes','') !~ '^[0-9]{1,4}$'
      or coalesce(args->>'studying','') not in ('true','false') then return '{"error":"invalid"}'::jsonb; end if;
    if (args->>'minutes')::int>1440 then return '{"error":"invalid"}'::jsonb; end if;
    if args ? 'weekMinutes' then
      if jsonb_typeof(args->'weekMinutes') <> 'string' or args->>'weekMinutes' !~ '^[0-9]{1,5}$' then
        return '{"error":"invalid"}'::jsonb;
      end if;
      week_total := (args->>'weekMinutes')::int;
      if week_total not between (args->>'minutes')::int and 10080 then
        return '{"error":"invalid"}'::jsonb;
      end if;
    end if;
    if args ? 'tierUnits' then
      if jsonb_typeof(args->'tierUnits') <> 'string' or args->>'tierUnits' !~ '^[0-9]{1,13}$' then
        return '{"error":"invalid"}'::jsonb;
      end if;
      tier_credit := (args->>'tierUnits')::bigint;
      if tier_credit > 3600000000000 or tier_credit % 360000 <> 0 then
        return '{"error":"invalid"}'::jsonb;
      end if;
    end if;
    if args ? 'runMinutes' then
      if jsonb_typeof(args->'runMinutes') <> 'string' or args->>'runMinutes' !~ '^[0-9]{1,4}$' then
        return '{"error":"invalid"}'::jsonb;
      end if;
      active_run := nullif((args->>'runMinutes')::int, 0);
      if args->>'studying' = 'true' and (args->>'minutes')::int > 0 then
        if active_run is null or active_run > (args->>'minutes')::int then
          return '{"error":"invalid"}'::jsonb;
        end if;
      elsif active_run is not null then
        return '{"error":"invalid"}'::jsonb;
      end if;
    end if;
    -- An update from an older client clears unsupported fields.
    update meter_private.people set sharing=true,study_day=sent_day,minutes=(args->>'minutes')::int,
      run_minutes=active_run,week_minutes=week_total,tier_units=tier_credit,
      sparse=case when args->>'sync'='2' then true end,
      studying=(args->>'studying')::boolean,seen=now() where id=me;
    -- Only this ID, already visible to direct friends, leaves via Realtime.
    notice := jsonb_build_object('peer',me);
    send_changes := true;
  when 'forget' then
    for peer in select case when a=me then b else a end from meter_private.pairs where a=me or b=me loop
      perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
    end loop;
    delete from meter_private.people where id=me;
    return '{"name":"","sharing":false,"members":[]}'::jsonb;
  when 'read' then null;
  else return '{"error":"invalid"}'::jsonb;
  end case;
  if op in ('invite','join','rename') and nick<>person.nickname then
    update meter_private.people set nickname=nick where id=me;
    send_changes := true;
  end if;
  if send_changes then
    for peer in select case when a=me then b else a end from meter_private.pairs where a=me or b=me loop
      perform realtime.send(notice,'changed','meter:'||peer::text,true);
    end loop;
    -- If the last friend disconnected, send a full snapshot so the client stops sharing.
    if op='update' and args->>'sync'='2' and found then
      return '{"ack":true}'::jsonb;
    end if;
  end if;

  select jsonb_build_object('name',p.nickname,'sharing',p.sharing,
    'code',case when p.expires>now() then p.token end,
    'expiresAt',case when p.expires>now() then extract(epoch from p.expires) end,
    'members',coalesce((
      select jsonb_agg(jsonb_build_object('id',f.id,'name',f.nickname,
        'minutes',case when not f.sharing then null when f.study_day=today then f.minutes else 0 end,
        'weekMinutes',case when f.sharing and f.seen is not null and f.study_day between monday and today then f.week_minutes end,
        'tierUnits',case when f.sharing and f.seen is not null then f.tier_units end,
        'state',visibility.state,
        'runMinutes',case when visibility.state='study' then f.run_minutes end,
        'updatedAt',case when f.sharing then extract(epoch from f.seen) end) ||
        case when f.sharing and f.sparse then '{"sparse":true}'::jsonb else '{}'::jsonb end)
      from meter_private.pairs link join meter_private.people f
        on f.id=case when link.a=me then link.b else link.a end
      cross join lateral (
        select case when not f.sharing then 'private'
          when f.seen is null or f.study_day is distinct from today
            or f.seen<=now()-(case when f.sparse then interval '6 minutes' else interval '3 minutes' end) then 'offline'
          when f.studying then 'study' else 'rest' end as state
      ) visibility
      where (link.a=me or link.b=me) and (requested is null or f.id=requested)
    ),'[]'::jsonb)) into result from meter_private.people p where p.id=me;
  if requested is not null then result := result || jsonb_build_object('partial',requested); end if;
  return result;
end;
$meter$;

revoke all on function public.meter_action(text,jsonb) from public, anon, authenticated;
grant execute on function public.meter_action(text,jsonb) to authenticated;
do $policy$ begin
  if not exists(select 1 from pg_policies where schemaname='realtime' and tablename='messages' and policyname='meter_personal_read') then
    create policy meter_personal_read on realtime.messages for select to authenticated
      using (extension='broadcast' and topic=(select realtime.topic()) and topic='meter:'||(select auth.uid())::text);
  end if;
end $policy$;
notify pgrst, 'reload schema';
commit;
