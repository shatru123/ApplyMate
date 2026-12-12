"use client";
import { useCallback, useEffect, useMemo, useState } from "react";

const API = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5080";
const emptyProfile = { fullName:"", email:"", phone:"", headline:"", summary:"", yearsExperience:0, skills:[], locations:[], remotePreferred:true, noticePeriod:"", expectedSalary:"", employmentHistoryJson:"[]", educationJson:"[]" };
async function api(path, options={}) {
  const response = await fetch(API + path, options);
  const body = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) throw new Error(body?.error || body?.title || "Request failed");
  return body;
}
export default function Home() {
  const [profile,setProfile] = useState(emptyProfile);
  const [matches,setMatches] = useState([]);
  const [applications,setApplications] = useState([]);
  const [resumes,setResumes] = useState([]);
  const [status,setStatus] = useState("Loading your local workspace…");
  const [busy,setBusy] = useState(false);
  const [greenhouse,setGreenhouse] = useState("");
  const [lever,setLever] = useState("");
  const [query,setQuery] = useState("");
  const [remoteOnly,setRemoteOnly] = useState(false);

  const refresh = useCallback(async () => {
    try {
      const [p,m,a,r] = await Promise.all([
        api("/api/v1/candidate/profile"), api("/api/v1/jobs/matches"),
        api("/api/v1/applications"), api("/api/v1/resumes")
      ]);
      setProfile({...emptyProfile,...p});
      setMatches(m); setApplications(a); setResumes(r);
      setStatus("Workspace connected · data stored locally in PostgreSQL");
    } catch (error) { setStatus(error.message + " — run docker compose up --build."); }
  },[]);
  useEffect(()=>{ refresh(); },[refresh]);

  const visibleMatches = useMemo(()=>matches.filter(x => {
    const job=x.job;
    const text=(job.title+" "+job.company+" "+job.location+" "+job.description).toLowerCase();
    return (!query || text.includes(query.toLowerCase())) && (!remoteOnly || job.isRemote);
  }),[matches,query,remoteOnly]);

  async function uploadResume(event) {
    const file=event.target.files?.[0]; if(!file)return;
    const form=new FormData(); form.append("file",file); setBusy(true); setStatus("Extracting resume content and building your candidate profile…");
    try {
      const result=await api("/api/v1/resumes",{method:"POST",body:form});
      setProfile({...emptyProfile,...result.profile});
      setStatus(result.warning || "Resume parsed. Review every extracted field and save your profile.");
      await refresh();
    } catch(error){setStatus(error.message);} finally{setBusy(false);event.target.value="";}
  }
  async function saveProfile() {
    setBusy(true);
    try {
      const saved=await api("/api/v1/candidate/profile",{method:"PUT",headers:{"Content-Type":"application/json"},body:JSON.stringify(profile)});
      setProfile({...emptyProfile,...saved}); setStatus("Candidate profile saved.");
    } catch(error){setStatus(error.message);} finally{setBusy(false);}
  }
  async function discoverJobs() {
    const gh=greenhouse.split(",").map(x=>x.trim()).filter(Boolean);
    const lv=lever.split(",").map(x=>x.trim()).filter(Boolean);
    if(!gh.length&&!lv.length){setStatus("Enter at least one public Greenhouse or Lever board slug.");return;}
    setBusy(true);setStatus("Checking configured public job boards…");
    try {const result=await api("/api/v1/jobs/discover",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({greenhouseBoards:gh,leverBoards:lv})});
      setStatus("Discovery complete: "+result.received+" openings retrieved, "+result.added+" new records added."); await refresh();
    } catch(error){setStatus(error.message);} finally{setBusy(false);}
  }
  async function prepareApplication(job) {
    try {
      const application=await api("/api/v1/applications",{method:"POST",headers:{"Content-Type":"application/json"},body:JSON.stringify({jobPostingId:job.id,resumeDocumentId:resumes[0]?.id||null,notes:"Review the original vacancy and complete the application manually.",coverLetter:""})});
      setStatus("Application prepared. You can now draft a tailored cover letter."); await refresh();
      return application;
    } catch(error){setStatus(error.message);return null;}
  }
  async function draftCoverLetter(id) {
    setBusy(true);
    try {await api("/api/v1/applications/"+id+"/draft-cover-letter",{method:"POST"});setStatus("Cover letter drafted. Review it before using it.");await refresh();}
    catch(error){setStatus(error.message);}finally{setBusy(false);}
  }
  async function updateStatus(id,statusValue) {
    try {await api("/api/v1/applications/"+id,{method:"PUT",headers:{"Content-Type":"application/json"},body:JSON.stringify({status:statusValue})});setStatus("Application status updated.");await refresh();}
    catch(error){setStatus(error.message);}
  }
  const setField=(key,value)=>setProfile(p=>({...p,[key]:value}));
  const stats=[["Matched jobs",matches.length],["Prepared applications",applications.length],["Resume versions",resumes.length],["Skills in profile",profile.skills?.length||0]];
  return <main className="shell">
    <header className="topbar">
      <div><div className="eyebrow">PERSONAL JOB SEARCH COPILOT</div><h1>ApplyMate <span style={{color:"#9baaff"}}>AI</span></h1><div className="subtle" style={{fontSize:13}}>Find relevant roles. Prepare stronger applications. Stay in control.</div></div>
      <div className="local-pill">● LOCAL WORKSPACE</div>
    </header>

    <section className="notice">
      <div><strong>Workspace status</strong><p>{status}</p></div>
      <div className="actions">
        <label className="btn" style={{display:"inline-flex",alignItems:"center"}}>Upload resume<input hidden type="file" accept=".pdf,.docx" onChange={uploadResume}/></label>
        <button className="btn secondary" onClick={refresh} disabled={busy}>Refresh</button>
      </div>
    </section>

    <section className="stats">{stats.map(([label,value])=><div className="stat" key={label}><label>{label}</label><strong>{value}</strong></div>)}</section>

    <div className="grid">
      <section className="panel">
        <h2>Candidate profile</h2><p className="hint">Upload your latest resume, then verify all extracted information. Your profile powers matching and the browser autofill helper.</p>
        <label className="field">Full name<input className="control" value={profile.fullName||""} onChange={e=>setField("fullName",e.target.value)} /></label>
        <label className="field">Email<input className="control" type="email" value={profile.email||""} onChange={e=>setField("email",e.target.value)} /></label>
        <label className="field">Phone<input className="control" value={profile.phone||""} onChange={e=>setField("phone",e.target.value)} /></label>
        <label className="field">Professional headline<input className="control" value={profile.headline||""} onChange={e=>setField("headline",e.target.value)} placeholder="Senior .NET Backend Engineer"/></label>
        <label className="field">Years of experience<input className="control" type="number" min="0" step="0.5" value={profile.yearsExperience||0} onChange={e=>setField("yearsExperience",Number(e.target.value))}/></label>
        <label className="field">Skills · comma separated<input className="control" value={(profile.skills||[]).join(", ")} onChange={e=>setField("skills",e.target.value.split(",").map(x=>x.trim()).filter(Boolean))}/></label>
        <label className="field">Locations · comma separated<input className="control" value={(profile.locations||[]).join(", ")} onChange={e=>setField("locations",e.target.value.split(",").map(x=>x.trim()).filter(Boolean))}/></label>
        <label className="field">Professional summary<textarea className="control" value={profile.summary||""} onChange={e=>setField("summary",e.target.value)}/></label>
        <label className="field">Employment history · JSON<textarea className="control" value={profile.employmentHistoryJson||"[]"} onChange={e=>setField("employmentHistoryJson",e.target.value)} style={{minHeight:90}} /></label>
        <label className="field">Education · JSON<textarea className="control" value={profile.educationJson||"[]"} onChange={e=>setField("educationJson",e.target.value)} style={{minHeight:75}} /></label>
        <div className="grid" style={{gridTemplateColumns:"1fr 1fr",gap:8}}>
          <label className="field">Notice period<input className="control" value={profile.noticePeriod||""} onChange={e=>setField("noticePeriod",e.target.value)} placeholder="e.g. 60 days"/></label>
          <label className="field">Expected salary<input className="control" value={profile.expectedSalary||""} onChange={e=>setField("expectedSalary",e.target.value)} placeholder="Optional"/></label>
        </div>
        <label className="inline"><input type="checkbox" checked={!!profile.remotePreferred} onChange={e=>setField("remotePreferred",e.target.checked)}/> Prioritize remote roles</label>
        <button className="btn" onClick={saveProfile} disabled={busy}>Save verified profile</button>
        {!!profile.skills?.length&&<div className="skill-list">{profile.skills.slice(0,30).map(s=><span className="chip" key={s}>{s}</span>)}</div>}
      </section>

      <section className="panel">
        <h2>Discover open jobs</h2><p className="hint">Search company career boards that publish public ATS feeds. Enter their board slugs; the app does not scrape login-only portals.</p>
        <label className="field">Greenhouse board slugs<input className="control" value={greenhouse} onChange={e=>setGreenhouse(e.target.value)} placeholder="company-one, company-two"/></label>
        <label className="field">Lever company slugs<input className="control" value={lever} onChange={e=>setLever(e.target.value)} placeholder="company-one, company-two"/></label>
        <button className="btn" onClick={discoverJobs} disabled={busy}>Discover jobs</button>
        <div style={{height:1,background:"var(--line)",margin:"20px 0"}}/>
        <h2>Application pipeline</h2>
        {applications.length===0?<div className="empty">No applications prepared yet. Save a matching job to start tracking it.</div>:applications.map(app=><div className="application" key={app.id}>
          <div><strong>{app.jobPosting?.title||"Job application"}</strong><div className="subtle" style={{marginTop:4}}>{app.jobPosting?.company||""}</div><div style={{display:"flex",gap:8,marginTop:8,flexWrap:"wrap"}}><span className="status">{app.status}</span>{app.coverLetter?<span className="chip">Cover letter ready</span>:null}</div>
            <div className="actions" style={{marginTop:9}}>{app.jobPosting?.url&&<a href={app.jobPosting.url} target="_blank" rel="noreferrer">Open vacancy ↗</a>}<button className="btn ghost" onClick={()=>draftCoverLetter(app.id)} disabled={busy}>Draft cover letter</button></div>
            {app.coverLetter && <details style={{marginTop:10}}><summary style={{cursor:"pointer",color:"#aebcff",fontSize:12}}>Review generated cover letter</summary><textarea className="control" readOnly value={app.coverLetter} style={{minHeight:150,marginTop:9}} /></details>}
          </div>
          <select className="control" aria-label="Application status" value={app.status} onChange={e=>updateStatus(app.id,e.target.value)} style={{width:130,alignSelf:"center"}}>
            {["Prepared","Applied","Interview","Offer","Rejected","Withdrawn"].map(s=><option key={s}>{s}</option>)}
          </select>
        </div>)}
        <div style={{height:1,background:"var(--line)",margin:"18px 0"}}/>
        <h2>Resume versions</h2>
        {resumes.length===0?<p className="empty">No resume uploaded yet.</p>:resumes.map(r=><div className="application" key={r.id}><span>{r.fileName}</span><span className="subtle">{Math.round(r.sizeBytes/1024)} KB</span></div>)}
      </section>
    </div>

    <section className="panel job-section">
      <h2>Recommended opportunities</h2><p className="hint">Match scores are transparent heuristic estimates based on detected skills and your remote preference. They are not hiring probabilities.</p>
      <div className="toolbar">
        <label className="field">Search roles<input className="control" value={query} onChange={e=>setQuery(e.target.value)} placeholder=".NET, backend, microservices"/></label>
        <label className="inline"><input type="checkbox" checked={remoteOnly} onChange={e=>setRemoteOnly(e.target.checked)}/> Remote only</label>
      </div>
      {visibleMatches.length===0?<div className="empty">No matching vacancies yet. Configure job boards and run discovery.</div>:visibleMatches.map(match=><article className="job" key={match.job.id}>
        <div style={{minWidth:0}}>
          <h3>{match.job.title}</h3><p>{match.job.company} · {match.job.location} · {match.job.source}</p>
          <p>{match.explanation}</p><p>Matched: {match.matchedSkills.join(", ")||"No exact detected skill overlap"}{match.missingSkills.length? " · Gaps: "+match.missingSkills.slice(0,6).join(", "):""}</p>
          <a href={match.job.url} target="_blank" rel="noreferrer">View original vacancy ↗</a>
        </div>
        <div className="job-right"><span className="score">{match.score}%</span><button className="btn" onClick={()=>prepareApplication(match.job)}>Prepare application</button></div>
      </article>)}
    </section>

    <footer className="footer">ApplyMate AI is a local, single-user MVP. Resume data stays in your local PostgreSQL/file volume unless you enable an external AI provider. AI outputs must be reviewed. The browser helper only fills empty fields; it never submits applications, bypasses login or interacts with CAPTCHA.</footer>
  </main>;
}
