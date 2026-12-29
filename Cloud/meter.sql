-- StudyMeter private friend and study room service.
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

-- Personal pairs are retained for old versions. Opting into rooms never imports a pair.
alter table meter_private.people add column if not exists room_only boolean not null default false;
create table if not exists meter_private.rooms (
  id uuid primary key default gen_random_uuid(),
  owner uuid not null references meter_private.people(id) on delete cascade,
  name text not null check(length(name) between 1 and 24),
  allow_invites boolean not null default true,
  created_at timestamptz not null default now()
);
create index if not exists meter_rooms_owner on meter_private.rooms(owner);
create table if not exists meter_private.room_members (
  room_id uuid references meter_private.rooms(id) on delete cascade,
  member_id uuid references meter_private.people(id) on delete cascade,
  joined_at timestamptz not null default now(),
  token text unique,
  expires timestamptz,
  primary key(room_id,member_id)
);
create index if not exists meter_rooms_member on meter_private.room_members(member_id,room_id);
-- Even a first-time visitor can preview a room before choosing a nickname.
create table if not exists meter_private.room_checks (
  profile uuid primary key references auth.users(id) on delete cascade,
  failures int not null default 0,
  window_start timestamptz not null default now()
);
alter table meter_private.rooms enable row level security;
alter table meter_private.room_members enable row level security;
alter table meter_private.room_checks enable row level security;
revoke all on meter_private.rooms, meter_private.room_members, meter_private.room_checks from public, anon, authenticated;

-- The two sharing domains are disjoint. Only users still on a legacy client see
-- their unswitched direct contacts. Group peers must share an actual room.
create or replace function meter_private.peers(viewer uuid, include_rooms boolean)
returns table (other_id uuid) language sql stable set search_path='' as $peers$
  select contact.id
    from meter_private.pairs p
    join meter_private.people viewer_profile on viewer_profile.id=viewer
    join meter_private.people contact on contact.id=case when p.a=viewer then p.b else p.a end
    where not include_rooms and not viewer_profile.room_only and not contact.room_only
      and (p.a=viewer or p.b=viewer)
  union select theirs.member_id
    from meter_private.room_members mine
    join meter_private.room_members theirs using(room_id)
    where include_rooms and mine.member_id=viewer and theirs.member_id<>viewer
$peers$;
revoke all on function meter_private.peers(uuid,boolean) from public, anon, authenticated;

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
  rooms_client boolean := coalesce(args->>'rooms'='1',false);
  room_title text := btrim(args->>'roomName');
  room_id_arg text := args->>'room';
  secret text := upper(args->>'code');
  target_room meter_private.rooms%rowtype;
  room_size int;
  attempts int;
  removed uuid;
  affected uuid[] := '{}';
  empty_snapshot jsonb := '{"name":"","sharing":false,"members":[]}'::jsonb;
  result jsonb;
begin
  if me is null then raise exception 'Unauthorized'; end if;
  if op='read' and args ? 'peer' then
    if jsonb_typeof(args->'peer') is distinct from 'string'
       or args->>'peer' !~* '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
      then return '{"error":"invalid"}'::jsonb; end if;
    requested := (args->>'peer')::uuid;
  end if;
  if rooms_client then
    if op in ('invite','join','remove') then return '{"error":"invalid"}'::jsonb; end if;
    if requested is null then
      empty_snapshot := empty_snapshot || jsonb_build_object('me',me,'rooms','[]'::jsonb,'direct','[]'::jsonb);
    end if;
  elsif op in ('createRoom','previewRoom','joinRoom','roomInvite','roomRevoke','roomPolicy','roomRemove','leaveRoom') then
    return '{"error":"invalid"}'::jsonb;
  end if;

  if op in ('invite','join','rename','createRoom','joinRoom') and
     (jsonb_typeof(args->'name') is distinct from 'string' or coalesce(length(nick),0) not between 1 and 20 or nick ~ '[[:cntrl:]]') then
    return '{"error":"name"}'::jsonb;
  end if;
  if op='createRoom' and (jsonb_typeof(args->'roomName') is distinct from 'string'
     or coalesce(length(room_title),0) not between 1 and 24 or room_title ~ '[[:cntrl:]]') then
    return '{"error":"roomName"}'::jsonb;
  end if;
  if rooms_client then
    -- Cut over exactly once, on this account's first room-aware call. Existing
    -- pair rows never become room memberships. Old pending invitations and
    -- the last direct-only snapshot must not be usable by future room peers.
    if exists(select 1 from meter_private.people where id=me and not room_only for update) then
      for peer in select other_id from meter_private.peers(me,false) loop
        perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
      end loop;
      update meter_private.people set room_only=true,token=null,expires=null,sharing=false,sparse=null,
        minutes=null,run_minutes=null,week_minutes=null,tier_units=null,study_day=null,studying=null,seen=null
        where id=me;
    end if;
  end if;
  if op in ('previewRoom','joinRoom') then
    insert into meter_private.room_checks(profile) values(me) on conflict do nothing;
    select failures into attempts from meter_private.room_checks where profile=me for update;
    update meter_private.room_checks set failures=0,window_start=now()
      where profile=me and window_start<=now()-interval '10 minutes';
    if not found and attempts>=8 then return '{"error":"rate"}'::jsonb; end if;
    -- Take the same profile → room lock order as policy and removal, then
    -- check the invitation again. A code cannot race a revoke or last seat.
    if op='joinRoom' then perform 1 from meter_private.people where id=me for update; end if;
    if jsonb_typeof(args->'code')='string' and secret ~ '^[0-9A-F]{8}$' then
      select r.* into target_room from meter_private.room_members m
        join meter_private.rooms r on r.id=m.room_id
        where m.token=secret and m.expires>now() and (op='previewRoom' or r.id::text=room_id_arg)
        for update of r;
    end if;
    if target_room.id is null or not exists (
      select 1 from meter_private.room_members m where m.room_id=target_room.id and m.token=secret
        and m.expires>clock_timestamp() and (m.member_id=target_room.owner or target_room.allow_invites)
    ) then
      update meter_private.room_checks set failures=failures+1 where profile=me;
      return '{"error":"code"}'::jsonb;
    end if;
    if exists(select 1 from meter_private.room_members where room_id=target_room.id and member_id=me) then
      return '{"error":"member"}'::jsonb;
    end if;
    select count(*) into room_size from meter_private.room_members where room_id=target_room.id;
    if room_size>=10 then return '{"error":"full"}'::jsonb; end if;
    if op='previewRoom' then
      return jsonb_build_object('id',target_room.id,'name',target_room.name,'count',room_size,
        'ownerName',(select nickname from meter_private.people where id=target_room.owner));
    end if;
  end if;
  if op in ('invite','join','rename','createRoom','joinRoom') then
    insert into meter_private.people(id,nickname,room_only) values(me,nick,rooms_client) on conflict(id) do nothing;
  end if;
  select * into person from meter_private.people where id=me for update;
  if not rooms_client and person.room_only and op not in ('read','forget') then
    return '{"error":"disabled"}'::jsonb;
  end if;
  if op in ('roomInvite','roomRevoke','roomPolicy','roomRemove','leaveRoom') then
    -- Only a current member may act on this room, even with a known UUID.
    select r.* into target_room from meter_private.rooms r
      where r.id::text=room_id_arg and exists (
        select 1 from meter_private.room_members m where m.member_id=me and m.room_id=r.id)
      for update;
    if target_room.id is null or not exists (
        select 1 from meter_private.room_members where member_id=me and room_id=target_room.id
      ) then return '{"error":"room"}'::jsonb; end if;
    if op in ('roomPolicy','roomRemove') and target_room.owner<>me then
      return '{"error":"denied"}'::jsonb;
    end if;
  elsif not found or (not rooms_client and person.room_only and op='read') then
    return empty_snapshot ||
      case when requested is null then '{}'::jsonb else jsonb_build_object('partial',requested) end;
  end if;

  case op
  when 'createRoom' then
    insert into meter_private.rooms(owner,name) values(me,room_title) returning * into target_room;
    insert into meter_private.room_members(room_id,member_id,token,expires)
      values(target_room.id,me,upper(substr(gen_random_uuid()::text,1,8)),now()+interval '30 minutes');
  when 'joinRoom' then
    insert into meter_private.room_members(room_id,member_id) values(target_room.id,me);
    affected := array(select member_id from meter_private.room_members where room_id=target_room.id);
  when 'roomInvite' then
    if target_room.owner<>me and not target_room.allow_invites then return '{"error":"denied"}'::jsonb; end if;
    if (select count(*) from meter_private.room_members where room_id=target_room.id)>=10 then
      return '{"error":"full"}'::jsonb;
    end if;
    update meter_private.room_members set token=upper(substr(gen_random_uuid()::text,1,8)), expires=now()+interval '30 minutes'
      where room_id=target_room.id and member_id=me;
  when 'roomRevoke' then
    update meter_private.room_members set token=null,expires=null where room_id=target_room.id and member_id=me;
  when 'roomPolicy' then
    if coalesce(args->>'allow','') not in ('true','false') then return '{"error":"invalid"}'::jsonb; end if;
    if target_room.allow_invites<>(args->>'allow')::boolean then
      update meter_private.rooms set allow_invites=(args->>'allow')::boolean where id=target_room.id;
      if target_room.allow_invites then
        update meter_private.room_members set token=null,expires=null where room_id=target_room.id and member_id<>me;
      end if;
      affected := array(select member_id from meter_private.room_members where room_id=target_room.id);
    end if;
  when 'roomRemove','leaveRoom' then
    if op='leaveRoom' then removed := me;
    else
      select member_id into removed from meter_private.room_members where room_id=target_room.id and member_id::text=args->>'id';
      if removed is null then return '{"error":"room"}'::jsonb; end if;
    end if;
    if removed=target_room.owner then return '{"error":"owner"}'::jsonb; end if;
    affected := array(select member_id from meter_private.room_members where room_id=target_room.id);
    delete from meter_private.room_members where room_id=target_room.id and member_id=removed;
    if op='roomRemove' then
      -- A removed user may know codes originally shared by other members.
      update meter_private.room_members set token=null,expires=null where room_id=target_room.id;
    end if;
  when 'invite' then
    update meter_private.people set token=upper(substr(replace(gen_random_uuid()::text,'-',''),1,8)),
      expires=now()+interval '10 minutes' where id=me;
  when 'join' then
    if person.window_start <= now()-interval '10 minutes' then
      update meter_private.people set failures=0,window_start=now() where id=me;
    elsif person.failures>=8 then return '{"error":"rate"}'::jsonb;
    end if;
    update meter_private.people set token=null,expires=null
      where token=upper(args->>'code') and expires>now() and id<>me and not room_only returning id into peer;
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
    delete from meter_private.pairs where ((a=me and b::text=args->>'id') or (b=me and a::text=args->>'id'))
      and exists(select 1 from meter_private.people p where p.id=case when a=me then b else a end and not p.room_only)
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
    -- Only an ID already visible to the recipient leaves via Realtime.
    notice := jsonb_build_object('peer',me);
    send_changes := true;
  when 'forget' then
    for peer in select other_id from meter_private.peers(me,person.room_only) loop
      perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
    end loop;
    delete from meter_private.people where id=me;
    delete from meter_private.room_checks where profile=me;
    return empty_snapshot;
  when 'read' then null;
  else return '{"error":"invalid"}'::jsonb;
  end case;
  if op in ('invite','join','rename','createRoom','joinRoom') and nick<>person.nickname then
    update meter_private.people set nickname=nick where id=me;
    send_changes := true;
  end if;
  if send_changes or cardinality(affected)>0 then
    -- Policy/membership changes require a full read even by removed peers.
    -- A normal study checkpoint still sends only one scoped change per person.
    for peer in
      select other_id from meter_private.peers(me,rooms_client) where send_changes
      union select id from unnest(affected) as u(id) where id<>me
    loop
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
      from meter_private.peers(me,rooms_client) link join meter_private.people f on f.id=link.other_id
      cross join lateral (
        select case when not f.sharing then 'private'
          when f.seen is null or f.study_day is distinct from today
            or f.seen<=now()-(case when f.sparse then interval '6 minutes' else interval '3 minutes' end) then 'offline'
          when f.studying then 'study' else 'rest' end as state
      ) visibility
      where requested is null or f.id=requested
    ),'[]'::jsonb)) into result from meter_private.people p where p.id=me;
  if requested is not null then result := result || jsonb_build_object('partial',requested); end if;
  if rooms_client and requested is null then
    result := result || jsonb_build_object('me',me,
      'direct','[]'::jsonb,
      'rooms',coalesce((
        select jsonb_agg(jsonb_build_object('id',r.id,'name',r.name,'owner',r.owner,
          'allowInvites',r.allow_invites,
          'ids',array(select k.member_id from meter_private.room_members k
                      where k.room_id=r.id order by k.joined_at,k.member_id),
          'code',case when m.expires>now() then m.token end,
          'expiresAt',case when m.expires>now() then extract(epoch from m.expires) end
        ) order by m.joined_at,r.id)
        from meter_private.room_members m join meter_private.rooms r on r.id=m.room_id
        where m.member_id=me
      ),'[]'::jsonb));
    if op='createRoom' then result := result || jsonb_build_object('createdRoom',target_room.id); end if;
  end if;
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
