(async function(){
 const status=document.getElementById("status"),button=document.getElementById("fill");
 button.addEventListener("click",async()=>{
  button.disabled=true;status.textContent="Loading local candidate profile…";
  try{
   const response=await fetch("http://localhost:5080/api/v1/candidate/profile");
   if(!response.ok)throw new Error("ApplyMate API is unavailable. Start Docker Compose.");
   const profile=await response.json();
   const [tab]=await chrome.tabs.query({active:true,currentWindow:true});
   if(!tab?.id)throw new Error("No active tab found.");
   const result=await chrome.scripting.executeScript({target:{tabId:tab.id},func:fillForm,args:[profile]});
   const count=result?.[0]?.result?.filled||0;
   status.textContent=count+" empty field(s) filled. Review the form before submitting.";
  }catch(error){status.textContent=error.message||"Could not autofill this page.";}
  finally{button.disabled=false;}
 });
 function fillForm(profile){
  const normalize=s=>(s||"").toLowerCase().replace(/[^a-z0-9]/g,"");
  const visible=el=>!!(el.offsetWidth||el.offsetHeight||el.getClientRects().length)&&!el.disabled&&el.type!=="hidden";
  const valueOf=el=>[el.name,el.id,el.getAttribute("autocomplete"),el.getAttribute("aria-label"),el.getAttribute("placeholder"),el.labels?.[0]?.innerText].filter(Boolean).join(" ").toLowerCase();
  const mappings=[
   {keys:["email","emailaddress","candidateemail"],value:profile.email},
   {keys:["phone","phonenumber","mobile","mobilenumber","telephone"],value:profile.phone},
   {keys:["fullname","yourname","candidate_name"],value:profile.fullName},
   {keys:["firstname","givenname"],value:(profile.fullName||"").trim().split(/\s+/)[0]},
   {keys:["lastname","familyname","surname"],value:(profile.fullName||"").trim().split(/\s+/).slice(1).join(" ")},
   {keys:["headline","jobtitle","currenttitle","professionalheadline"],value:profile.headline},
   {keys:["location","city","currentlocation"],value:(profile.locations||[])[0]}
  ];
  let filled=0;
  const elements=[...document.querySelectorAll("input,textarea,select")].filter(visible);
  for(const el of elements){
   if((el.value||"").trim()||el.readOnly||el.type==="checkbox"||el.type==="radio"||el.type==="file"||el.tagName==="SELECT")continue;
   const key=normalize(valueOf(el));if(!key)continue;
   let match=mappings.find(m=>m.keys.some(k=>key.includes(normalize(k)))&&m.value);
   if(!match&&el.type==="email"&&profile.email)match=mappings[0];
   if(!match&&el.type==="tel"&&profile.phone)match=mappings[1];
   if(!match)continue;
   const descriptor=Object.getOwnPropertyDescriptor(Object.getPrototypeOf(el),"value");
   if(descriptor?.set)descriptor.set.call(el,match.value);else el.value=match.value;
   el.dispatchEvent(new Event("input",{bubbles:true}));el.dispatchEvent(new Event("change",{bubbles:true}));filled++;
  }
  return {filled};
 }
})();