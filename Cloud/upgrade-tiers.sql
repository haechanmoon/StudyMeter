-- 1.6/1.7 to 1.8. Add a nullable snapshot field without re-granting or touching any data.
do $tier$
declare
  fn regprocedure := 'public.meter_action(text,jsonb)'::regprocedure;
  src text := pg_get_functiondef(fn);
  prior text := (select md5(prosrc) from pg_proc where oid=fn);
begin
  if prior = '254ef07d276183fea714310deeee6515' then return; end if;
  if prior <> 'c33e05425f336d586179cfe07a9ed6c3' then raise exception 'Unexpected meter_action version'; end if;
  perform set_config('lock_timeout','3s',true);
  alter table meter_private.people add column tier_units bigint
    check (tier_units between 0 and 3600000000000 and tier_units % 360000 = 0);
  src := replace(src,'week_total int;', $x$week_total int;
  tier_credit bigint;$x$);
  src := replace(src,'week_minutes=null,study_day=null', $x$week_minutes=null,tier_units=null,
      study_day=null$x$);
  src := replace(src,$x$args ? 'weekMinutes' or sent_day$x$, $x$args ? 'weekMinutes' or args ? 'tierUnits' or sent_day$x$);
  src := replace(src,$x$if args ? 'runMinutes' then$x$,$x$if args ? 'tierUnits' then
      if jsonb_typeof(args->'tierUnits') <> 'string' or args->>'tierUnits' !~ '^[0-9]{1,13}$' then
        return '{"error":"invalid"}'::jsonb;
      end if;
      tier_credit := (args->>'tierUnits')::bigint;
      if tier_credit > 3600000000000 or tier_credit % 360000 <> 0 then
        return '{"error":"invalid"}'::jsonb;
      end if;
    end if;
    if args ? 'runMinutes' then$x$);
  src := replace(src,'week_minutes=week_total,studying=',$x$week_minutes=week_total,tier_units=tier_credit,
      studying=$x$);
  src := replace(src,$x$'state',visibility.state,$x$,$x$'tierUnits',case when f.sharing and f.seen is not null then f.tier_units end,
        'state',visibility.state,$x$);
  execute src;
  if (select md5(prosrc) from pg_proc where oid=fn) <> '254ef07d276183fea714310deeee6515' then raise exception 'Unexpected meter_action result'; end if;
end;
$tier$;
select md5(prosrc) as body_version,
       exists(select 1 from pg_attribute where attrelid='meter_private.people'::regclass
         and attname='tier_units' and atttypid='bigint'::regtype and not attisdropped) as tier_column
from pg_proc where oid='public.meter_action(text,jsonb)'::regprocedure;
