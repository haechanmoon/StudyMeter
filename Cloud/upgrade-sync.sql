-- Upgrade only the known StudyMeter RPC. No rows, grants or other applications are rewritten.
do $sync$
declare
  fn regprocedure := 'public.meter_action(text,jsonb)'::regprocedure;
  src text := pg_get_functiondef(fn);
  prior text := (select md5(prosrc) from pg_proc where oid=fn);
begin
  if prior = 'cf3927095d605fa09049f402afd030bb' then return; end if;
  if prior <> '254ef07d276183fea714310deeee6515' then raise exception 'Unexpected meter_action version'; end if;
  perform set_config('lock_timeout','3s',true);
  alter table meter_private.people add column sparse boolean;
  src := replace(src,$old$  peer uuid;$old$,$new$  peer uuid;
  requested uuid;
  notice jsonb := '{}'::jsonb;$new$);
  src := replace(src,$old$  if me is null then raise exception 'Unauthorized'; end if;$old$,$new$  if me is null then raise exception 'Unauthorized'; end if;
  if op='read' and args ? 'peer' then
    if jsonb_typeof(args->'peer') is distinct from 'string'
       or args->>'peer' !~* '^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$'
      then return '{"error":"invalid"}'::jsonb; end if;
    requested := (args->>'peer')::uuid;
  end if;$new$);
  src := replace(src,$old$  if not found then return '{"name":"","sharing":false,"members":[]}'::jsonb; end if;$old$,$new$  if not found then
    return '{"name":"","sharing":false,"members":[]}'::jsonb ||
      case when requested is null then '{}'::jsonb else jsonb_build_object('partial',requested) end;
  end if;$new$);
  src := replace(src,$old$set sharing=false,minutes=null$old$,$new$set sharing=false,sparse=null,minutes=null$new$);
  src := replace(src,$old$      studying=(args->>'studying')::boolean,seen=now() where id=me;$old$,$new$      sparse=case when args->>'sync'='2' then true end,
      studying=(args->>'studying')::boolean,seen=now() where id=me;
    -- Only this ID, already visible to direct friends, leaves via Realtime.
    notice := jsonb_build_object('peer',me);$new$);
  src := replace(src,$old$      perform realtime.send('{}'::jsonb,'changed','meter:'||peer::text,true);
    end loop;
  end if;$old$,$new$      perform realtime.send(notice,'changed','meter:'||peer::text,true);
    end loop;
    -- If the last friend disconnected, send a full snapshot so the client stops sharing.
    if op='update' and args->>'sync'='2' and found then
      return '{"ack":true}'::jsonb;
    end if;
  end if;$new$);
  src := replace(src,$old$        'updatedAt',case when f.sharing then extract(epoch from f.seen) end))$old$,$new$        'updatedAt',case when f.sharing then extract(epoch from f.seen) end) ||
        case when f.sharing and f.sparse then '{"sparse":true}'::jsonb else '{}'::jsonb end)$new$);
  src := replace(src,$old$f.seen<now()-interval '3 minutes' or f.study_day is distinct from today$old$,$new$f.study_day is distinct from today
            or f.seen<=now()-(case when f.sparse then interval '6 minutes' else interval '3 minutes' end)$new$);
  src := replace(src,$old$      where link.a=me or link.b=me$old$,$new$      where (link.a=me or link.b=me) and (requested is null or f.id=requested)$new$);
  src := replace(src,$old$  return result;$old$,$new$  if requested is not null then result := result || jsonb_build_object('partial',requested); end if;
  return result;$new$);
  execute src;
  if (select md5(prosrc) from pg_proc where oid=fn) <> 'cf3927095d605fa09049f402afd030bb' then raise exception 'Unexpected meter_action result'; end if;
end;
$sync$;
select md5(prosrc) as body_version,
       exists(select 1 from pg_attribute where attrelid='meter_private.people'::regclass
         and attname='sparse' and atttypid='boolean'::regtype and not attisdropped) as sparse_column
from pg_proc where oid='public.meter_action(text,jsonb)'::regprocedure;
