function update(){chrome.runtime.sendMessage({type:"status"},r=>{document.getElementById("status").textContent=r?.status || "Sem conexão";});}
document.getElementById("refresh").onclick=()=>{chrome.runtime.sendMessage({type:"refresh"},()=>{setTimeout(update,500);});};
update();setInterval(update,1000);
