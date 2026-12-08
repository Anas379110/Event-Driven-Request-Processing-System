# Kubernetes manifests (deploy-ready)

Production deployment of the full system: one Deployment per service, a Kafka
StatefulSet (KRaft), Postgres StatefulSet, and KEDA `ScaledObject`s that drive
HPA from real Kafka consumer lag (`keda.sh/kafka` scaler on the lag of each
consumer group).

These manifests are complete and deploy-ready. They are not applied to a live
cluster in the free-hosted instance: no permanent free Kubernetes exists, so
the hosted demo runs the same images on a container host instead. Apply with:

    kubectl apply -k k8s/

Requires the KEDA operator on the cluster for the ScaledObjects.
