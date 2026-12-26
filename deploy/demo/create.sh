#!/usr/bin/env bash
# Makes the machine of the demo in Google Cloud, in a project of its own. Run it in Cloud Shell (https://shell.cloud.google.com):
#
#   curl -fsSL https://raw.githubusercontent.com/SuperMo0/Payzo/main/deploy/demo/create.sh | bash
#
# With a web address of your own, such as payzo.example:
#
#   curl -fsSL https://raw.githubusercontent.com/SuperMo0/Payzo/main/deploy/demo/create.sh | bash -s payzo.example
#
# It can run again: what is there already stays. README.md beside this says how to stop and delete everything.
set -euo pipefail

main() {
  local host=${1:-} name=payzo-demo region=europe-west1 zone=europe-west1-b
  local files=https://raw.githubusercontent.com/SuperMo0/Payzo/main/deploy/demo
  export CLOUDSDK_CORE_DISABLE_PROMPTS=1

  # A project of its own, so that deleting it deletes everything, and nothing here touches your other projects.
  local project
  project=$(gcloud projects list --filter='labels.payzo=demo AND lifecycleState=ACTIVE' --format='value(projectId)' | head -1)
  if [[ -z $project ]]; then
    project=$name-$(openssl rand -hex 3)
    gcloud projects create "$project" --name='Payzo demo' --labels=payzo=demo
  fi
  # On its own, so that running this again also repairs a project that has no billing account yet.
  if [[ $(gcloud billing projects describe "$project" --format='value(billingEnabled)') != True ]]; then
    local billing
    billing=$(gcloud billing accounts list --filter=open=true --format='value(name.basename())' | head -1)
    if [[ -z $billing ]]; then
      echo "There is no open billing account. Open https://console.cloud.google.com/billing, add one, and run this again." >&2
      exit 1
    fi
    gcloud billing projects link "$project" --billing-account="$billing" > /dev/null
  fi
  export CLOUDSDK_CORE_PROJECT=$project
  echo "Project: $project"
  gcloud services enable compute.googleapis.com

  gcloud compute addresses describe $name --region=$region > /dev/null 2>&1 ||
    gcloud compute addresses create $name --region=$region
  local address
  address=$(gcloud compute addresses describe $name --region=$region --format='value(address)')

  # People come in on two ports. To look at the machine, you come through Google's own door, with your Google account.
  gcloud compute firewall-rules describe $name-web > /dev/null 2>&1 ||
    gcloud compute firewall-rules create $name-web --allow=tcp:80,tcp:443,udp:443 --target-tags=$name
  gcloud compute firewall-rules describe $name-ssh > /dev/null 2>&1 ||
    gcloud compute firewall-rules create $name-ssh --allow=tcp:22 --source-ranges=35.235.240.0/20 --target-tags=$name

  local script
  script=$(mktemp)
  curl -fsSL $files/machine.sh -o "$script"
  if gcloud compute instances describe $name --zone=$zone > /dev/null 2>&1; then
    gcloud compute instances add-metadata $name --zone=$zone --metadata-from-file=startup-script="$script"
    # Without a name, the one that it has stays.
    [[ -z $host ]] || gcloud compute instances add-metadata $name --zone=$zone --metadata=payzo-host="$host"
  else
    # It has no Google account, so whoever breaks into it finds no way from there into the project.
    gcloud compute instances create $name --zone=$zone --machine-type=e2-small \
      --image-project=ubuntu-os-cloud --image-family=ubuntu-2404-lts-amd64 --boot-disk-size=20GB --boot-disk-type=pd-balanced \
      --address=$name --tags=$name --no-service-account --no-scopes --shielded-secure-boot \
      --metadata=enable-oslogin=TRUE,payzo-host="$host" --metadata-from-file=startup-script="$script"
  fi

  # Google's own rules would let the whole internet knock at the door for administrators.
  for rule in default-allow-ssh default-allow-rdp; do
    gcloud compute firewall-rules delete $rule > /dev/null 2>&1 || true
    if gcloud compute firewall-rules describe $rule > /dev/null 2>&1; then
      echo "Please delete the firewall rule $rule by hand: gcloud compute firewall-rules delete $rule --project $project" >&2
    fi
  done

  echo
  if [[ -n $host ]]; then
    echo "At your registrar, let these two names lead to $address (an A record for each): $host and bank.$host"
  else
    host=payzo.${address//./-}.sslip.io
    echo "If you have given it a name of your own before, it keeps that one."
  fi
  echo "In about ten minutes the demo is on https://$host"
  echo "Project: $project, address: $address"
}

main "$@"
