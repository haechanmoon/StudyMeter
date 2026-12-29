import {PGlite} from '../build/dbtest/node_modules/@electric-sql/pglite/dist/index.js';
import { readFileSync } from 'node:fs';
import assert from 'node:assert/strict';
const db = new PGlite();
await db.exec("create role anon; create role authenticated; create schema auth; create table auth.users(id uuid primary key); create function auth.uid() returns uuid language sql as $$ select current_setting('test.uid')::uuid $$; create schema realtime; create table realtime.messages(topic text, extension text, payload jsonb, event text, private boolean); create function realtime.topic() returns text language sql as $$ select current_setting('test.topic') $$; create function realtime.send(jsonb,text,text,boolean) returns void language sql as $$ insert into realtime.messages values ($3,'broadcast',$1,$2,$4) $$;");
// Exercise the guarded 2.1.5 migration against the exact schema it expects,
// then keep the existing compatibility suite running on the current RPC.
const syncSQL=readFileSync(new URL('fixtures/meter-2.1.5.sql',import.meta.url),'utf8');
const sql=readFileSync(new URL('meter.sql',import.meta.url),'utf8');
// Reconstruct the prior RPC from the guarded replacements, avoiding a second
// copy of the production function. The migration validates its exact version.
const upgrade=readFileSync(new URL('upgrade-sync.sql',import.meta.url),'utf8');
let prior=syncSQL.replace('alter table meter_private.people add column if not exists sparse boolean;', '');
const tags=/\$old\$([\s\S]*?)\$old\$,\$new\$([\s\S]*?)\$new\$/g;
for(const [,before,after] of [...upgrade.matchAll(tags)].reverse()) {
  assert.ok(prior.includes(after));
  prior=prior.replace(after,()=>before);
}
await db.exec(prior);
const productionRpc=async ()=>(await db.query("select prosrc,proacl from pg_proc where oid='public.meter_action(text,jsonb)'::regprocedure")).rows[0];
const [a,b,c]=[0,1,2].map(()=>crypto.randomUUID());
for(const id of [a,b,c])await db.query('insert into auth.users values($1)',[id]);
async function call(user,op,args={}) {
  await db.query("select set_config('test.uid',$1,false)",[user]);
  const row=await db.query('select public.meter_action($1,$2) as v',[op,JSON.stringify(args)]);
  return row.rows[0].v;
}
const day=(await db.query("select to_char((now() at time zone 'Asia/Seoul') - interval '5 hours','YYYY-MM-DD') as day")).rows[0].day;
const info={day,minutes:"203",studying:"true"};
assert.equal((await call(b,'read')).name,"");
const invite=()=>call(a,'invite',{name:'Alpha'});
const join=(u,code)=>call(u,'join',{name:'Beta',code});
let old=await invite();
assert.match(old.code,/^[A-F0-9]{8}$/);
assert.ok(Math.abs(old.expiresAt-Date.now()/1000-600)<3);
let token=(await invite()).code;
assert.equal((await join(a,token)).error,'code');
assert.equal((await join(b,old.code)).error,'code');
await db.exec("update meter_private.people set expires=now()-interval '1 second'");
assert.equal((await join(b,token)).error,'code');
await invite(); await call(a,'revoke');
assert.equal((await call(a,'read')).code,null);
token=(await invite()).code;
const result=await join(b,token);
assert.equal(result.members.length,1);
assert.deepEqual(result.members[0],{id:a,name:"Alpha",minutes:null,runMinutes:null,weekMinutes:null,tierUnits:null,updatedAt:null,state:"private"});
assert.equal((await join(c,token)).error,'code');
assert.equal((await call(a,'read')).code,null);
assert.equal((await call(b,'update',info)).error,'disabled');
assert.equal((await call(a,'share',{...info,day:'2020-01-01'})).error,'invalid');
const friend=async()=>(await call(b,'read')).members[0];
const events=async()=>(await db.query('select count(*)::int as n from realtime.messages')).rows[0].n;
const credit=25_200*360_000; // Challenger, above the 32-bit limit
const active={...info,minutes:'12',runMinutes:'7',weekMinutes:'1820',tierUnits:String(credit)};
const before=await events();
assert.equal((await call(a,'share',active)).sharing,true);
assert.equal(await events(),before+1); // day, run, week, tier share one invalidation
const current=await friend();
assert.equal(current.state,'study');
assert.equal(current.minutes,12);
assert.equal(current.runMinutes,7);
assert.equal(current.weekMinutes,1820);
assert.equal(current.tierUnits,credit);
assert.equal((await call(c,'read')).members.length,0);
const grants=(await productionRpc()).proacl;
await db.exec(upgrade);
await db.exec(upgrade);
const migrated=await productionRpc();
assert.deepEqual(migrated.proacl,grants);
assert.equal(migrated.prosrc,syncSQL.split('$meter$')[1]);
assert.deepEqual(await friend(),current);
await db.exec(sql); await db.exec(sql); // a repeated rollout keeps the existing pair and its snapshot
assert.deepEqual(await friend(),current);
for (const changes of [
  ...['0','-1','13','7.5','1e1','',null,7,true,{}].map(runMinutes=>({runMinutes})),
  ...['0','11','-1','12.5','1e3','','10081','999999',null,12,true,{}].map(weekMinutes=>({weekMinutes})),
  ...['-1','1','359999','360001','3600000360000','99999999999999','1e3','',null,360000,true,{}].map(tierUnits=>({tierUnits})),
  {minutes:'1440',runMinutes:'1441'}, {minutes:'0'}, {studying:'false'}
]) {
  assert.equal((await call(a,'update',{...active,...changes})).error,'invalid');
}
assert.deepEqual(await friend(),current);
assert.equal(await events(),before+1);
for(const n of [1,1440]){
  await call(a,'update',{...active,minutes:String(n),runMinutes:String(n)});
  assert.equal((await friend()).runMinutes,n);
}
// A 1.2 client can keep publishing daily totals without a run duration.
await call(a,'update',info);
assert.equal((await friend()).state,'study');
assert.equal((await friend()).minutes,203);
assert.equal((await friend()).runMinutes,null);
assert.equal((await friend()).weekMinutes,null);
assert.equal((await friend()).tierUnits,null);
await call(a,'update',{...active,minutes:'0',runMinutes:'0',weekMinutes:'0',tierUnits:'0'});
assert.equal((await friend()).minutes,0);
assert.equal((await friend()).runMinutes,null);
assert.equal((await friend()).weekMinutes,0);
assert.equal((await friend()).tierUnits,0);
await call(a,'update',{...info,runMinutes:'10',weekMinutes:'320'});
assert.equal((await friend()).tierUnits,null);
await call(a,'update',{...active,weekMinutes:'10080'});
assert.equal((await friend()).weekMinutes,10080);
// An older build may publish a run with no weekly total.
await call(a,'update',{...info,runMinutes:'10'});
assert.equal((await friend()).weekMinutes,null);
assert.equal((await friend()).runMinutes,10);
for(const rest of [{},{runMinutes:'0'}]){
  await call(a,'update',active);
  await call(a,'update',{...info,studying:'false',...rest});
  assert.equal((await friend()).state,'rest');
  assert.equal((await friend()).runMinutes,null);
}
await call(a,'update',active);
await db.exec("update meter_private.people set seen=now()-interval '200 seconds'");
assert.equal((await friend()).state,'offline');
assert.equal((await friend()).tierUnits,credit);
assert.equal((await friend()).minutes,12);
assert.equal((await friend()).runMinutes,null);
assert.equal((await friend()).weekMinutes,1820);
await db.exec("update meter_private.people set seen=now(),study_day='2025-04-30'");
assert.equal((await friend()).state,'offline');
assert.equal((await friend()).minutes,0);
assert.equal((await friend()).runMinutes,null);
assert.equal((await friend()).weekMinutes,null);
// Simulate the Seoul clock inside this isolated database only. Changing study
// days resets today's minutes, while only Monday 05:00 clears the week.
const at = stamp => db.exec(sql.replaceAll("now() at time zone 'Asia/Seoul'", "timestamp '" + stamp + "'"));
await at('2027-01-02 18:25:00');
await assert.rejects(()=>db.exec(upgrade),/Unexpected meter_action version/);
await call(a,'update',{...active,day:'2027-01-02'});
await at('2027-01-03 04:59:59');
assert.equal((await friend()).minutes,12);
await at('2027-01-03 05:00:00');
assert.equal((await friend()).minutes,0);
assert.equal((await friend()).weekMinutes,1820);
await call(a,'update',{...active,day:'2027-01-03'});
const oldMonday={...info,day:'2027-01-04'};
await at('2027-01-04 03:59:59');
assert.equal((await call(b,'share',oldMonday)).error,'invalid');
await at('2027-01-04 04:00:00');
assert.equal((await call(b,'share',{...oldMonday,tierUnits:'0'})).error,'invalid');
assert.equal((await call(b,'share',oldMonday)).sharing,true);
assert.equal((await db.query('select study_day from meter_private.people where id=$1',[b])).rows[0].study_day,'2027-01-04');
assert.equal((await call(a,'read')).members[0].minutes,0);
assert.equal((await call(a,'update',{...active,day:'2027-01-04'})).error,'invalid');
assert.equal((await call(b,'update',{...info,day:'2027-01-05'})).error,'invalid');
assert.equal((await call(b,'update',{...info,day:null})).error,'invalid');
await at('2027-01-04 04:59:59');
assert.equal((await call(b,'update',oldMonday)).sharing,true);
assert.equal((await call(a,'update',{...active,day:'2027-01-03'})).sharing,true);
assert.equal((await friend()).minutes,12);
assert.equal((await friend()).weekMinutes,1820);
await at('2027-01-04 05:00:00');
assert.equal((await friend()).tierUnits,credit);
assert.equal((await call(a,'read')).members[0].minutes,203);
assert.equal((await call(b,'update',{...info,day:'2027-01-03'})).error,'invalid');
assert.equal((await call(b,'update',{...info,day:'2027-01-05'})).error,'invalid');
assert.equal((await friend()).minutes,0);
assert.equal((await friend()).weekMinutes,null);
await call(a,'update',{...active,day:'2027-01-04',weekMinutes:'12'});
assert.equal((await friend()).weekMinutes,12);
await db.exec(sql);
await call(a,'update',active);
await call(a,'hide');
assert.equal((await friend()).state,'private');
assert.equal((await friend()).minutes,null);
assert.equal((await friend()).runMinutes,null);
assert.equal((await friend()).weekMinutes,null);
assert.equal((await friend()).tierUnits,null);
assert.deepEqual((await db.query('select run_minutes,week_minutes,tier_units from meter_private.people where id=$1',[a])).rows[0],
                 {run_minutes:null,week_minutes:null,tier_units:null});
await call(a,'rename',{name:'바다'});
assert.equal((await call(b,'read')).members[0].name,'바다');
assert.equal((await call(c,'remove',{id:a})).members.length,0);
assert.equal((await call(a,'read')).members.length,1);
await call(a,'share',active);
assert.equal((await friend()).tierUnits,credit);
await call(b,'remove',{id:a});
assert.equal((await call(a,'read')).members.length,0);
assert.equal((await call(b,'read')).members.length,0);
for(let n=1;n<=7;n++)assert.equal((await join(c,'ZZZZZZZZ')).error,'code');
assert.equal((await join(c,'12345678')).error,'rate');
assert.ok((await db.query("select * from realtime.messages")).rows.every(x=>[a,b].map(id=>'meter:'+id).includes(x.topic)));
// Scoped reads are authorized against actual pairs even when the requested
// UUID is known to a caller. Invalid identifiers never fall back to a full list.
const targeted=(who,peer)=>call(who,'read',{peer});
const sparse={...active,sync:'2'};
assert.deepEqual((await call(a,'update',sparse)).members,[]); // last friend removed
await join(b,(await invite()).code);
await db.query("update meter_private.people set window_start=now()-interval '11 minutes' where id=$1",[c]);
await join(c,(await invite()).code);
assert.equal((await call(a,'read')).members.length,2);
for(const invalid of [null,0,'','foo',{},[b]]) assert.equal((await targeted(a,invalid)).error,'invalid');
assert.deepEqual((await targeted(b,c)).members,[]);
assert.deepEqual((await targeted(a,a)).members,[]);
assert.deepEqual((await targeted(a,b)).members.map(m=>m.id),[b]);
assert.equal((await targeted(a,b)).partial,b);
const messages=async()=>(await db.query('select * from realtime.messages')).rows;
await db.exec('delete from realtime.messages');
assert.equal((await call(a,'share',sparse)).members.length,2);
assert.deepEqual(await call(a,'update',sparse),{ack:true});
const sent=await messages();
assert.equal(sent.length,4);
for(const id of [b,c]) {
  const scoped=await targeted(id,a);
  assert.deepEqual(scoped.members,(await call(id,'read')).members);
  assert.equal(scoped.partial,a);
  assert.equal(scoped.members[0].sparse,true);
  const toFriend=sent.filter(m=>m.topic==='meter:'+id);
  assert.equal(toFriend.length,2);
  for(const m of toFriend) assert.deepEqual(m,{topic:'meter:'+id,extension:'broadcast',payload:{peer:a},event:'changed',private:true});
}
await db.query("update meter_private.people set seen=now()-interval '310 seconds' where id=$1",[a]);
assert.equal((await friend()).state,'study');
await db.query("update meter_private.people set seen=now()-interval '360 seconds' where id=$1",[a]);
assert.equal((await friend()).state,'offline');
assert.equal((await call(a,'update',active)).members.length,2);
assert.equal((await friend()).sparse,undefined);
await db.query("update meter_private.people set seen=now()-interval '180 seconds' where id=$1",[a]);
assert.equal((await friend()).state,'offline');
await call(a,'update',sparse);
await db.exec('delete from realtime.messages');
await call(a,'hide');
assert.equal((await friend()).sparse,undefined);
assert.equal((await db.query("select sparse from meter_private.people where id=$1",[a])).rows[0].sparse,null);
assert.equal((await call(a,'update',sparse)).error,'disabled');
await call(a,'rename',{name:'Alpha Again'});
await call(a,'remove',{id:c});
assert.deepEqual((await targeted(c,a)).members,[]);
assert.deepEqual((await targeted(a,c)).members,[]);
await call(a,'forget');
assert.deepEqual((await targeted(b,a)).members,[]);
assert.equal((await messages()).length,6);
for(const m of await messages()) assert.deepEqual(m.payload,{});
console.log('PASS Guarded sync upgrade, scoped peer authorization, minimal private events, sparse expiry, compact acknowledgements, legacy fallback');
await db.exec('set role anon');
await assert.rejects(()=>db.query("select public.meter_action('read')"));
await db.exec('set role authenticated');
await assert.rejects(()=>db.query('select * from meter_private.people'));
await call(b,'forget');
await db.close();
console.log('PASS PostgreSQL migration, grants, private pairs, replay, expiry, limits, run and weekly minutes, tier credit, legacy clients at 04:00, visibility, Seoul Monday 05:00, offline, hide, rename, removal, channel targeting');
