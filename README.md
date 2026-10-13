# نظام معالجة الطلبات المبني على الأحداث
**Event-Driven Order Processing System** · التصنيف: خلفية (Backend)

> هذا المشروع خاص بشركة/عميل محدد، والكود المصدري غير منشور.
> Private client work — the source code is not public.

## نبذة عن المشروع
نظام طلبات بـ Microservices يستخدم Kafka كـ Event Bus.

## أبرز النقاط
- نمط Saga للمعاملات الموزعة
- Outbox Pattern للاتساق المعاملاتي
- HPA على Kubernetes بناءً على Kafka Consumer Lag

## الدور
مطوّر Backend: تصميم وبناء الخدمات الخلفية وواجهات API، وإدارة قواعد البيانات والتخزين المؤقت، وتنفيذ المصادقة والأمان وتحسين الأداء.

## التقنيات المستخدمة
C#, ASP.NET Core, Apache Kafka, PostgreSQL, Docker, Kubernetes, Saga Pattern

التفاصيل في [TECHSTACK.md](./TECHSTACK.md).
